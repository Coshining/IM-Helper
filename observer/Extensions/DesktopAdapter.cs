#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void RegisterPlugins()
        {
            Pages.Add("IM 插件", scope => new IMHelper.Extensions.PluginPanel(scope));
        }
    }
}

namespace IMHelper.Extensions
{
    internal sealed class PluginPanel : FlowLayoutPanel
    {
        private readonly DesktopScope scope;
        private readonly Catalog catalog;
        private readonly ComboBox installed = new ComboBox { Width = 235, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox details = Box(134), output = Box(182);
        private readonly Label status = Ui.Label("默认合成演练；试运行前请核对来源及摘要。", 600);
        private readonly Button trial = Ui.Button("试运行"), enable = Ui.Button("本次启用", true);
        private readonly Button export = Ui.Button("导出脱敏摘要");
        private readonly CheckBox synthetic = new CheckBox { Text = "仅合成窗口（不启动程序）", AutoSize = true, Checked = true };
        private Package selected;
        private CancellationTokenSource running;
        private string summary;

        private static TextBox Box(int height)
        {
            return new TextBox { ReadOnly = true, Multiline = true, Width = 610, Height = height, ScrollBars = ScrollBars.Vertical };
        }

        internal PluginPanel(DesktopScope scope)
        {
            this.scope = scope;
            if (!scope.Synthetic)
            {
                var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IM-Helper", "Plugins");
                catalog = new Catalog(folder, scope.Account);
                RefreshList();
            }
            FlowDirection = FlowDirection.TopDown; WrapContents = false; AutoScroll = true;
            Padding = new Padding(12);
            synthetic.Enabled = !scope.Synthetic;
            synthetic.CheckedChanged += delegate { ResetView(); };
            var browse = Ui.Button("选择包并验证");
            var load = Ui.Button("查看" ); var previous = Ui.Button("回退预览");
            var remove = Ui.Button("卸载"); var disable = Ui.Button("禁用");
            Controls.AddRange(new Control[] { Ui.Label("第三方插件 · 只读预览，不核验身份、不入库、不发送。", 610),
                Ui.Row(browse, installed, load, previous, remove), details, synthetic,
                Ui.Row(trial, enable, disable, export), status, output });
            browse.Click += delegate { Safe(Browse); };
            load.Click += delegate { Safe(() => Review(catalog.Load(Chosen(), false))); };
            previous.Click += delegate { Safe(() => Review(catalog.Load(Chosen(), true))); };
            remove.Click += delegate { Safe(Uninstall); };
            disable.Click += delegate { ResetView(); };
            trial.Click += delegate { Safe(() => Start(false)); };
            enable.Click += delegate { Safe(() => Start(true)); };
            export.Click += delegate { Safe(Export); };
            load.Enabled = previous.Enabled = remove.Enabled = !scope.Synthetic;
            installed.SelectionChangeCommitted += delegate { ResetView(); selected = null; details.Clear(); trial.Enabled = false; };
            trial.Enabled = enable.Enabled = export.Enabled = false;
        }

        private void Safe(Action action)
        {
            if (scope.Stop.IsCancellationRequested || IsDisposed) return;
            try { action(); }
            catch (Exception error) { Fail(error); }
        }

        private void Fail(Exception error)
        {
            ResetView();
            status.Text = "已拒绝或暂停：" + (error is InvalidDataException ? error.Message : error.GetType().Name);
            Audit.Write("plugin_failed v=1 type=" + error.GetType().Name);
        }

        private void RefreshList()
        {
            installed.Items.Clear(); installed.Items.AddRange(catalog.Ids);
            installed.SelectedIndex = installed.Items.Count == 0 ? -1 : 0;
        }

        private string Chosen()
        {
            if (installed.SelectedItem == null) throw new InvalidDataException("请先选择已登记包");
            return installed.SelectedItem.ToString();
        }

        private void Uninstall()
        {
            var id = Chosen();
            ResetView();
            if (MessageBox.Show(this, "移除该插件所有版本登记？不删除源目录或记忆。\n" + id, "卸载", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (scope.Stop.IsCancellationRequested || IsDisposed) return;
            catalog.Remove(id); RefreshList(); selected = null; details.Clear(); trial.Enabled = false;
            status.Text = "已卸载，不影响记忆。";
        }

        private void Browse()
        {
            ResetView();
            using (var dialog = new OpenFileDialog { Filter = "插件清单|manifest.toml", CheckFileExists = true, RestoreDirectory = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || scope.Stop.IsCancellationRequested || IsDisposed) return;
                Review(new Package(Path.GetDirectoryName(dialog.FileName)));
            }
        }

        private void Review(Package package)
        {
            ResetView();
            selected = package;
            details.Text = package.Id + "  v" + package.Version + "  ·  " + package.Entry + "  ·  " + package.Target + " " + package.Lowest +
                " 至 " + package.Highest + "\r\n声明：" + String.Join(", ", package.Capabilities) + "；权限：" + String.Join(", ", package.Permissions) +
                "\r\nSHA256 " + package.Digest + "\r\n路径：" + package.Folder + "\r\n作者说明（未核实）：" + package.Compatibility;
            status.Text = "摘要完整不等于来源可信。新版本必须重新试运行与授权。";
            trial.Enabled = true;
        }

        private void ResetView()
        {
            Stop();
            output.Clear(); enable.Enabled = export.Enabled = false; trial.Enabled = selected != null;
            status.Text = "已停止，未授予操作权。";
        }

        private void Stop()
        {
            var session = running; running = null;
            if (session != null) session.Cancel();
        }

        private void Start(bool activate)
        {
            ResetView();
            var package = selected;
            if (synthetic.Checked)
            {
                output.Text = new VirtualIM(package.Layout).Certify(package);
                status.Text = activate ? "已启用合成回放，不访问桌面。" : "合成试运行通过，不授予实际观察权限。";
                enable.Enabled = !activate;
                return;
            }
            if (scope.Synthetic || package.Permissions.Any(permission => permission != "read"))
                throw new InvalidDataException("当前发布策略只允许只读包，禁止写入、截图、联网和打开会话");
            string text = (package.IsProgram ? "将执行本机程序，进程隔离不是安全沙箱，程序可使用你的本机权限。" : "将使用 UIA 读取目标可见控件。") +
                "\n请确认已核实来源、平台许可和此版本，只读观察目标应用所有匹配窗口。\n" + package.Target + " / " + package.Id + " v" +
                package.Version + "\n" + package.Folder + "\n" + package.Digest + "\n" + (activate ? "登记该版本并持续观察至禁用或暂停？" : "仅试读一次？");
            if (MessageBox.Show(this, text, "本机只读授权", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes ||
                scope.Stop.IsCancellationRequested || IsDisposed) return;
            Audit.Write("plugin_approved actor=local policy=observe-v1 digest=" + package.Digest.Substring(0, 12) + " trial=" + !activate);
            trial.Enabled = false;
            running = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop);
            Observe(package, running, activate);
        }

        private async void Observe(Package package, CancellationTokenSource session, bool activate)
        {
            var token = session.Token;
            IObservationSource source = null;
            bool registered = false;
            try
            {
                status.Text = "正在核验并连接…";
                source = await Task.Run(() => ObservationFactory.Start(package, package.Digest, new[] { "read" }, token), token);
                do
                {
                    var windows = await Task.Run(() => source.Read(token), token);
                    if (token.IsCancellationRequested || IsDisposed || running != session) return;
                    if (activate && !registered) { catalog.Install(package); RefreshList(); registered = true; }
                    output.Text = String.Join("\r\n\r\n", windows.Select(item => Preview.Describe(item.Chat, false)));
                    summary = "v1\r\n" + String.Join("\r\n", windows.Select(item => Preview.Describe(item.Chat, true)));
                    status.Text = (activate ? "只读观察中" : "试运行完成") + " · 匹配窗口 " + windows.Length + "；内容仅本地预览。";
                    enable.Enabled = !activate; export.Enabled = true;
                    if (!activate) break;
                    await Task.Delay(900, token);
                } while (!token.IsCancellationRequested);
            }
            catch (Exception error) { if (!token.IsCancellationRequested && !IsDisposed && running == session) Fail(error); }
            finally
            {
                if (running == session) running = null;
                ThreadPool.QueueUserWorkItem(delegate {
                    try { if (source != null) source.Dispose(); }
                    finally { session.Dispose(); }
                });
            }
        }

        private void Export()
        {
            var preview = summary;
            if (MessageBox.Show(this, preview, "仅导出以下脱敏诊断到 logs？", MessageBoxButtons.YesNo) != DialogResult.Yes ||
                IsDisposed || scope.Stop.IsCancellationRequested || !export.Enabled) return;
            File.WriteAllText(Path.Combine(Audit.Root, "logs", "plugin-preview.txt"), preview);
            status.Text = "已导出 logs/plugin-preview.txt";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Stop();
            base.Dispose(disposing);
        }
    }
}
#endif
