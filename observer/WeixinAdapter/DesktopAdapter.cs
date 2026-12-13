#if IMHELPER_APP
using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.WeixinDevice;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void RegisterWeixin()
        {
            var profile = new IMHelper.WeixinDevice.Profile();
            var preflight = new Preflight(profile);
            var roots = new RootCheckEntry(preflight, () => new WindowsRoot());
            var driver = new IMHelper.WeixinDevice.WriteDriver(preflight.Connect);
            WriteDriver = driver;
            Observers.Add("普通微信 · 结构化核验", driver.Bind);
            Observers.Add(RootCheckEntry.Mode, roots.Run);
            Observers.Add("微信日常 · 独立授权", driver.Daily);
            Pages.Add("微信设备", scope => WindowGrant.Restricted(scope) ?
                (Control)new DevicePage(scope, roots.For(scope)) : new DailyPage(scope, Gate, profile, driver.PreviewFor(scope)));
        }
    }
}

namespace IMHelper.WeixinDevice
{
    internal sealed class DevicePage : FlowLayoutPanel
    {
        internal static Label TextLine(string text)
        {
            return new Label { AutoSize = true, MaximumSize = new Size(630, 0), Text = text, UseMnemonic = false,
                Margin = new Padding(4, 7, 4, 7) };
        }

        internal DevicePage(DesktopScope scope, RootCheckEntry.Report report)
        {
            AutoScroll = true; FlowDirection = FlowDirection.TopDown; WrapContents = false; Padding = new Padding(16);
            var result = TextLine("根控件兼容性：未知");
            report.Changed = value => {
                if (!IsDisposed && !scope.Stop.IsCancellationRequested)
                    result.Text = "根控件兼容性：" + (value == RootResult.Match ? "匹配" :
                        value == RootResult.Mismatch ? "不匹配" : "未知");
            };
            report.Changed(report.Result);
            Disposed += delegate { report.Changed = null; };
            Controls.AddRange(new Control[] {
                TextLine("普通微信 4.2.1.11 · 限定文件传输助手独立窗"), result,
                TextLine("仅在选择“普通微信 · 仅检查根控件”并完成两次选窗确认后检查一次。匹配仅表示独立聊天窗结构相符，不证明账号或联系人身份。"),
                TextLine("未授权未读发现、打开或发送。不能核实空草稿、输入保护、本人方向、原消息锚点和回显，W3 / W4 / W6 / W7 未实测。") });
        }
    }

    internal sealed class DailyPage : FlowLayoutPanel
    {
        private readonly DesktopScope scope;
        private readonly DesktopGate gate;
        private readonly Profile profile;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 30000 };
        private readonly Label status = DevicePage.TextLine("仅跟随已打开的会话 · 未扫描。");
        private readonly CheckBox discover = new CheckBox { Text = "本次允许发现未读", AutoSize = true };
        private readonly CheckBox scroll = new CheckBox { Text = "允许空闲 30 秒后翻页", AutoSize = true };
        private readonly TextBox omit = new TextBox { Width = 240, AccessibleName = "排除会话编号" };
        private readonly TextBox auto = new TextBox { Width = 240, AccessibleName = "自动打开白名单" };
        private readonly ListBox list = new ListBox { Width = 540, Height = 100 };
        private readonly Button open = new Button { AutoSize = true, Text = "复核并打开所选未读", Enabled = false };
        private Inbox inbox;
        private bool running;

        internal DailyPage(DesktopScope scope, DesktopGate gate, Profile profile, PreviewSession preview)
        {
            this.scope = scope; this.gate = gate; this.profile = profile;
            AutoScroll = true; FlowDirection = FlowDirection.TopDown; WrapContents = false; Padding = new Padding(16);
            if (preview != null) Controls.Add(new Pairing(preview));
            else Controls.Add(DevicePage.TextLine("临时预览请在插件与范围中启用“微信日常 · 独立授权”。"));
            Controls.AddRange(new Control[] {
                DevicePage.TextLine("普通微信 · 日常模式（须另行授权）"),
                DevicePage.TextLine("聊天依赖窗口、账号、联系人和末尾位置复核。未取得校准和写入许可时禁止代发或托管。"),
                DevicePage.TextLine("未读收件箱 · 开启后每 30 秒检查。排除优先，打开可能改变焦点和已读状态，不授权托管。"),
                DevicePage.TextLine("排除会话编号（逗号分隔）"), omit,
                DevicePage.TextLine("自动打开白名单（可留空）"), auto, scroll, discover, status, list, open });
            discover.Enabled = scroll.Enabled = omit.Enabled = auto.Enabled = Permitted();
            if (!discover.Enabled) status.Text = "未获日常模式授权或未完成稳定账号和会话标识校准，扫描与打开已关闭。";
            discover.CheckedChanged += async delegate { await Switch(); };
            timer.Tick += async delegate { await RefreshInbox(null); };
            list.SelectedIndexChanged += delegate {
                var row = list.SelectedItem as Unread;
                open.Enabled = !running && discover.Checked && row != null && row.CanOpen;
            };
            open.Click += async delegate { var row = list.SelectedItem as Unread; if (row != null) await RefreshInbox(row); };
        }

        private bool Permitted()
        {
            return !IsDisposed && !scope.Synthetic && !WindowGrant.Restricted(scope) && scope.Stop.CanBeCanceled &&
                scope.CanAccess(VerifiedChat.Plugin) &&
                !scope.Stop.IsCancellationRequested && profile.ListAccount != null && profile.Unread != null &&
                profile.Selected != null && profile.DailyConsent != null && profile.DailyConsent(scope);
        }

        private static string[] Names(string value)
        {
            return value.Split(',', '，').Select(name => name.Trim()).Where(name => name.Length > 0).ToArray();
        }

        private async Task Switch()
        {
            timer.Stop();
            if (inbox != null) inbox.Stop();
            list.Items.Clear(); open.Enabled = false;
            status.Text = "仅跟随已打开窗口 · 已取消扫描和待打开操作。";
            scroll.Enabled = omit.Enabled = auto.Enabled = !discover.Checked && Permitted();
            if (!discover.Checked || !Permitted()) return;
            inbox = new Inbox(scope, gate, new UiaInbox(scope.Account, new Weixin(), false,
                profile.ListAccount, profile.Unread, profile.Selected));
            inbox.Configure(true, scroll.Checked, Names(omit.Text), Names(auto.Text));
            timer.Start();
            await RefreshInbox(null);
        }

        private async Task RefreshInbox(Unread selected)
        {
            if (running || !discover.Checked || !Permitted() || inbox == null) return;
            var current = inbox;
            running = true; open.Enabled = false;
            try
            {
                await Task.Run(() => {
                    if (selected != null) current.Open(selected, false);
                    else
                    {
                        current.Scan();
                        foreach (var item in current.Rows) if (current.Open(item, true)) break;
                    }
                }, scope.Stop);
                if (!Permitted() || current != inbox || !discover.Checked) return;
                list.Items.Clear(); list.Items.AddRange(current.Rows);
                status.Text = current.Checked.ToString("HH:mm:ss") + " · " +
                    (current.Gap == null ? "检查完成" : "部分覆盖：" + current.Gap);
            }
            catch (OperationCanceledException) { }
            finally { running = false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (inbox != null) inbox.Stop();
            }
            base.Dispose(disposing);
        }
    }
}
#endif
