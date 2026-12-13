using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using IMHelper.App;

namespace IMHelper.Moments
{
    internal sealed partial class MomentsPanel : UserControl
    {
        readonly DesktopGate gate;
        readonly string account, contact;
        readonly bool group, synthetic;
        readonly CancellationToken stop;
        internal readonly MomentsAccess Access;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 3000 };
        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly Label state = new Label { Dock = DockStyle.Top, Height = 56, UseMnemonic = false, Padding = new Padding(8) };
        Book book;
        NotifyIcon tray;
        CancellationTokenSource running;
        DateTime due;
        bool locked, failed;

        internal MomentsPanel(string account, string contact, bool group, bool synthetic, CancellationToken stop, DesktopGate gate,
            DesktopScope scope = null)
        {
            this.account = account; this.contact = contact; this.group = group; this.synthetic = synthetic;
            Access = new MomentsAccess(account, stop, scope);
            this.stop = Access.Stop; this.gate = gate;
            if (this.stop.IsCancellationRequested) return;
            try
            {
                book = synthetic ? new Book() : Access.Open(Vault.Root());
                if (book.Advance(DateTime.Now)) Access.Write(book);
                this.stop.ThrowIfCancellationRequested();
                Controls.Add(tabs); Controls.Add(state);
                BuildList(); BuildReports(); BuildSettings();
                tabs.SelectedIndex = book.Rules.Enabled ? 0 : 2;
                due = book.LastTry.AddMinutes(book.Rules.Interval);
                RefreshViews();
                if (!synthetic)
                {
                    SystemEvents.SessionSwitch += Switch;
                    timer.Tick += (sender, args) => {
                        if (Access.Allowed) { Tick(); return; }
                        Cancel(); ClearDraft(); timer.Stop(); tabs.Visible = false;
                        if (tray != null) tray.Visible = false;
                        state.Text = "当前访问已撤销";
                    };
                    timer.Start();
                }
            }
            catch { Dispose(); throw; }
        }

        void Switch(object sender, SessionSwitchEventArgs args)
        {
            if (IsDisposed || stop.IsCancellationRequested) return;
            if (args.Reason == SessionSwitchReason.SessionLock || args.Reason == SessionSwitchReason.RemoteDisconnect)
            {
                locked = true; Cancel(); ClearDraft(); Visible = false;
                if (tray != null) tray.Visible = false;
            }
            if (args.Reason == SessionSwitchReason.SessionUnlock) { locked = false; Visible = true; }
        }

        void Cancel() { if (running != null) running.Cancel(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Cancel(); RevokeSuggestion(); timer.Dispose();
                if (!synthetic) SystemEvents.SessionSwitch -= Switch;
                if (tray != null) tray.Dispose();
                if (Access != null) Access.Dispose();
            }
            base.Dispose(disposing);
        }

        bool Active { get { return !IsDisposed && !locked && !failed && Access.Allowed; } }

        void Status()
        {
            string last = book.Complete == default(DateTime) ? "尚无" : book.Complete.ToString("MM-dd HH:mm:ss");
            state.Text = account + "　·　" + book.Status + "\r\n上次完整检查：" + last + "　未读 " +
                book.Posts.Count(item => !item.Read && !item.Ignored) + (book.Rules.Enabled ?
                "　每 " + book.Rules.Interval + " 分钟定时检查（非实时）" : "");
        }

        bool Save(bool render = true, bool preserveEdits = false)
        {
            if (!Active) return false;
            if (!preserveEdits || !book.Rules.Enabled || current == null || !book.Posts.Contains(current)) ClearDraft();
            try
            {
                if (!synthetic) Access.Write(book);
            }
            catch (Exception)
            {
                failed = true; Cancel(); ClearDraft(); timer.Stop(); tabs.Visible = false;
                state.Text = "加密保存失败，已暂停。更改可能未落盘，请检查存储后重新打开。";
                return false;
            }
            if (render) RefreshViews(preserveEdits);
            return true;
        }

        void Notify(string text)
        {
            try
            {
                if (tray == null) tray = new NotifyIcon { Icon = SystemIcons.Information, Text = "朋友圈" };
                tray.Visible = true;
                tray.ShowBalloonTip(5000, "朋友圈", text, ToolTipIcon.Info);
            }
            catch (Exception) { state.Text = "通知不可用，请在动态中心查看"; }
        }

        async void Tick()
        {
            if (!Active || !book.Rules.Enabled || synthetic) return;
            var now = DateTime.Now;
            bool changed = book.Advance(now);
            string notice = book.TakeNotice(now);
            if ((changed || notice != null) && !Save(changed || notice != null, true)) return;
            if (notice != null) Notify(notice);
            if (running != null || now < due) return;
            using (var current = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                running = current;
                current.CancelAfter(20000);
                var window = new WeixinFeed(book.Rules, account);
                var poll = new Poll(gate, current.Token, book, now);
                try
                {
                    await Task.Run(() => poll.Run(window));
                    if (!Active || current.IsCancellationRequested && DateTime.Now < now.AddSeconds(20)) return;
                    poll.Apply(book);
                    if (window.VerifiedAccount != null) book.RecordOwner(window.VerifiedAccount);
                    due = poll.Failure != null ? now.AddSeconds(30) : now.AddMinutes(book.Rules.Interval);
                    Save(preserveEdits: true);
                    Audit.Write("moments v1 round=" + Guid.NewGuid().ToString("N") + " complete=" + (book.Complete == now) +
                        " ms=" + (long)(DateTime.Now - now).TotalMilliseconds);
                }
                catch (Exception) { if (Active) { due = now.AddMinutes(1); state.Text = "检查中断，请核对本机环境"; } }
                finally { running = null; }
            }
        }
    }
}
