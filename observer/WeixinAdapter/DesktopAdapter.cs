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
            var driver = new IMHelper.WeixinDevice.WriteDriver(preflight.Connect);
            WriteDriver = driver;
            Observers.Add("普通微信 · 结构化核验", driver.Bind);
            Pages.Add("微信设备", scope => new DevicePage(scope, Gate, profile, preflight));
        }
    }
}

namespace IMHelper.WeixinDevice
{
    internal sealed class DevicePage : FlowLayoutPanel
    {
        private readonly DesktopScope scope;
        private readonly DesktopGate gate;
        private readonly Profile profile;
        private readonly Preflight preflight;
        private readonly CancellationTokenSource stop;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 30000 };
        private readonly Label result = TextLine("未检查 · 写入关闭。缺少已校准的账号和会话唯一标识。");
        private readonly Label coverage = TextLine("仅跟随已打开窗口 · 未扫描其他会话。");
        private readonly Button probe = new Button { AutoSize = true, Text = "5 秒后仅预检前台文件传输助手" };
        private readonly CheckBox discover = new CheckBox { Text = "跟随并发现未读（仅本次）", AutoSize = true };
        private readonly CheckBox scroll = new CheckBox { Text = "允许空闲 30 秒后分页", AutoSize = true };
        private readonly TextBox omit = new TextBox { Width = 220, AccessibleName = "排除会话编号" };
        private readonly TextBox auto = new TextBox { Width = 220, AccessibleName = "自动打开白名单" };
        private readonly ListBox list = new ListBox { Width = 540, Height = 100 };
        private readonly Button open = new Button { AutoSize = true, Text = "复核并打开所选未读", Enabled = false };
        private Inbox inbox;
        private bool running;

        private static Label TextLine(string text)
        {
            return new Label { AutoSize = true, MaximumSize = new Size(630, 0), Text = text, UseMnemonic = false,
                Margin = new Padding(4, 7, 4, 7) };
        }

        internal DevicePage(DesktopScope scope, DesktopGate gate, Profile profile, Preflight preflight)
        {
            this.scope = scope; this.gate = gate; this.profile = profile; this.preflight = preflight;
            stop = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop);
            AutoScroll = true; FlowDirection = FlowDirection.TopDown; WrapContents = false; Padding = new Padding(16);
            probe.Enabled = !scope.Synthetic && !scope.Group && scope.Contact == "文件传输助手";
            discover.Enabled = scroll.Enabled = omit.Enabled = auto.Enabled = !scope.Synthetic && profile.InboxReady;
            Controls.AddRange(new Control[] {
                TextLine("普通微信 4.2.1.11 · 本机设备核验"),
                TextLine("只核对当前前台独立窗，不搜索、不切换、不读取剪贴板。标题和 OCR 不能确认账号、对象或群内真实提及。"),
                probe, result,
                TextLine("W3 / W4 未实测：空草稿、无组词、目标绑定、方向、授权、唯一操作号及原文回读缺一不可。仅新增本人同文气泡可判回显；失败或未知不重试。"),
                TextLine("W7 未实测：未能核验原消息、发言人和真实提及目标时，禁止群托管。"),
                TextLine("未读收件箱 · W6 未实测，缺少账号与列表项稳定标识时停用扫描和打开。"),
                discover, scroll, TextLine("排除会话编号（逗号分隔，优先于白名单）"), omit,
                TextLine("自动打开白名单（可留空；打开可能改变焦点和已读状态，不授权托管）"), auto,
                coverage, list, open });
            probe.Click += async delegate { await Probe(); };
            discover.CheckedChanged += async delegate { await Switch(); };
            timer.Tick += async delegate { await RefreshInbox(null); };
            list.SelectedIndexChanged += delegate { var row = list.SelectedItem as Unread;
                open.Enabled = !running && discover.Checked && row != null && row.CanOpen; };
            open.Click += async delegate { var row = list.SelectedItem as Unread; if (row != null) await RefreshInbox(row); };
        }

        private async Task Probe()
        {
            if (stop.IsCancellationRequested || scope.Synthetic) return;
            probe.Enabled = false;
            result.Text = "等待 5 秒；请本人保持目标窗在前台。仅核验，不发送。";
            var token = stop.Token;
            try
            {
                await Task.Delay(5000, token);
                string status = await Task.Run(() => {
                    using (var lease = gate.TryEnter(DesktopPriority.Confirm, token))
                        return preflight.Check(scope, () => lease != null && lease.Valid);
                }, token);
                if (!token.IsCancellationRequested) result.Text = status;
            }
            catch (OperationCanceledException) { }
            finally { if (!token.IsCancellationRequested) probe.Enabled = true; }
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
            coverage.Text = "仅跟随已打开窗口 · 已取消扫描和待打开操作。";
            scroll.Enabled = omit.Enabled = auto.Enabled = !discover.Checked && profile.InboxReady;
            if (!discover.Checked || !profile.InboxReady || scope.Synthetic || stop.IsCancellationRequested) return;
            inbox = new Inbox(scope, gate, new UiaInbox(scope.Account, new Weixin(), false,
                profile.Account, profile.Unread, profile.Selected));
            inbox.Configure(true, scroll.Checked, Names(omit.Text), Names(auto.Text));
            timer.Start();
            await RefreshInbox(null);
        }

        private async Task RefreshInbox(Unread selected)
        {
            if (running || !discover.Checked || stop.IsCancellationRequested || inbox == null) return;
            var current = inbox;
            var token = stop.Token;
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
                }, token);
                if (token.IsCancellationRequested || current != inbox || !discover.Checked) return;
                list.Items.Clear(); list.Items.AddRange(current.Rows);
                coverage.Text = current.Checked.ToString("HH:mm:ss") + " · " +
                    (current.Gap == null ? "检查完成" : "部分覆盖：" + current.Gap);
            }
            catch (OperationCanceledException) { }
            finally { running = false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                timer.Dispose();
                if (inbox != null) inbox.Stop();
                stop.Cancel(); stop.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
#endif
