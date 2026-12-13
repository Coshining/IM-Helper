using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace IMHelper.App
{
    internal sealed partial class DesktopHost : ApplicationContext
    {
        internal readonly ConsoleWindow Console;
        internal readonly ReplyPane Pane;
        internal readonly ContextMenuStrip Menu = new ContextMenuStrip();
        private readonly DesktopModules modules;
        private readonly EventWaitHandle stop;
        private readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer { Interval = 120 };
        private readonly NotifyIcon tray;
        private readonly FollowWindow follow;
        private readonly WindowPicker picker;
        private WindowCandidate frozen;
        private Selection selection;
        private DesktopScope scope;
        private CancellationTokenSource session;
        private IDesktopObserver observer;
        private WindowWorkspaces workspaces;
        private ObservedChat active;
        private ObservedChat revoked;
        private int sample, generation;
        private bool exiting, polling;
        private volatile bool locked;
        private readonly string[] messages = { "周六开门吗？", "你好", "谢谢", "帮我锁定周六的名额，订金能退吧？" };

        internal DesktopHost(EventWaitHandle stop, DesktopModules modules, bool test = false)
        {
            this.stop = stop; this.modules = modules;
            this.testing = test;
            Console = new ConsoleWindow(modules);
            Pane = new ReplyPane(modules) { Dock = DockStyle.Fill };
            Console.Session.Controls.Add(Pane); Pane.BringToFront();
            follow = new FollowWindow(Console, Pane);
            Console.Start.Click += delegate { Guard(Start); };
            Console.Next.Click += delegate { Guard(() => Sample(false)); };
            Console.Switch.Click += delegate { Guard(() => Sample(true)); };
            Console.Pause.Click += delegate { Pause(); };
            Pane.Pause.Click += delegate { Pause(); };
            Console.Exit.Click += delegate { Quit(); };
            Console.FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (exiting) return;
                if (args.CloseReason != CloseReason.UserClosing) { Quit(); return; }
                args.Cancel = true;
                if (session == null) Pause();
                Console.Hide();
                if (tray != null) tray.ShowBalloonTip(3000, "控制台已隐藏", "观察并未暂停。右键托盘可全部暂停或退出。", ToolTipIcon.Info);
            };
            Menu.Items.Add("打开控制台", null, delegate { Show(); });
            Menu.Items.Add("全部暂停", null, delegate { Pause(); });
            Menu.Items.Add("退出", null, delegate { Quit(); });
            if (!test)
            {
                tray = new NotifyIcon { Text = "IM-Helper · 未启用", Icon = SystemIcons.Application, ContextMenuStrip = Menu, Visible = true };
                tray.DoubleClick += delegate { Show(); };
                SystemEvents.SessionSwitch += SessionChanged;
                SystemEvents.PowerModeChanged += PowerChanged;
                poll.Tick += delegate {
                    if (stop.WaitOne(0)) { Quit(); return; }
                    if (polling || locked) return;
                    polling = true;
                    try { Guard(Poll); } finally { polling = false; }
                };
                poll.Start();
            }
            else { Console.Opacity = 0; Console.ShowInTaskbar = false; }
            Console.Show();
            picker = test ? new WindowPicker((number, key) => false, delegate { }, () => IntPtr.Zero, () => 0) : new WindowPicker(Console.Handle);
            modules.ContextInvalidated += InvalidateContext;
        }

        private void InvalidateContext(DesktopScope affected)
        {
            if (Console.IsDisposed || exiting) return;
            if (Console.InvokeRequired)
            {
                Console.Invoke(new Action<DesktopScope>(InvalidateContext), affected);
                return;
            }
            foreach (var range in ranges.ToArray())
                if (SameScope(range.Scope, affected)) range.Workspaces.Invalidate();
            if (!SameScope(scope, affected)) return;
            modules.Gate.Pause();
            if (workspaces != null) workspaces.Invalidate();
            revoked = active ?? revoked;
            active = null;
            Pane.Reset(false);
            Pane.Feedback.Text = "资料或授权已变化，旧建议和审批已失效。请等待新来信或重新启用。";
        }

        private void Show()
        {
            if (locked || exiting) return;
            Console.Show(); Console.WindowState = FormWindowState.Normal; Console.Activate();
        }

        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                Audit.Write("desktop_failure type=" + error.GetType().Name);
                Pause(); Console.Status.Text = "模块异常，已全部暂停。请核对插件及本机配置。";
            }
        }

        private void SessionChanged(object sender, SessionSwitchEventArgs args)
        {
            locked = args.Reason != SessionSwitchReason.SessionUnlock && args.Reason != SessionSwitchReason.ConsoleConnect;
            modules.Gate.Pause();
            if (!Console.IsDisposed && Console.IsHandleCreated)
                Console.BeginInvoke(new Action(delegate { Console.Hide(); follow.Hide(); Pause(); }));
        }

        private void Start()
        {
            if (locked || session != null || processingPrivacy || exiting) return;
            int mode = Console.Mode.SelectedIndex;
            string account = Console.Account.Text.Trim(), contact = Console.Contact.Text.Trim();
            if (mode > 0 && (account.Length == 0 || contact.Length == 0))
            { Console.Status.Text = "请填写本机账号档案及会话范围。"; return; }
            if (mode >= 2 && !Console.Consent.Checked)
            { Console.Status.Text = "未授权本次观察，插件未启动。"; return; }
            if (Console.AssistantOnly)
            {
                if (contact != "文件传输助手" || Console.Group.Checked)
                {
                    Console.Consent.Checked = false;
                    Console.Status.Text = "未启动：仅限已打开的前台文件传输助手独立窗。";
                    return;
                }
                if (!picker.Arm(window => Guard(() => Selected(window))))
                { Console.Status.Text = "组合键不可用，未选取窗口。"; return; }
                Console.Picking(true);
                Console.Status.Text = "15 秒内在目标独立窗按 Ctrl + Alt + F8，点全部暂停可取消。";
                return;
            }
            if (mode != 0 && contact != "文件传输助手" && !testing && !EnsurePrivacy()) return;
            ActivateScope(IntPtr.Zero);
        }

        private void Selected(IntPtr window)
        {
            if (window == IntPtr.Zero || locked || exiting || !Console.AssistantOnly || !Console.Consent.Checked ||
                frozen != null || !(frozen = new WindowCandidate(window)).Valid)
            {
                Pause(); Console.Status.Text = "选取超时或无法核验指定窗口，请重新授权。"; return;
            }
            if (!picker.Arm(confirmed => Guard(() => ConfirmSelection(confirmed)), window))
            { Pause(); Console.Status.Text = "无法注册确认键，请重新选窗。"; return; }
            Console.Status.Text = "候选已冻结。请保持同窗前台，15 秒内按 Ctrl + Alt + F9 确认。";
        }

        private void ConfirmSelection(IntPtr window)
        {
            Desktop.PollWindowEvents();
            if (locked || exiting || stop.WaitOne(0) || frozen == null || !Console.AssistantOnly ||
                !Console.Consent.Checked || (selection = frozen.Confirm(window, Selection.Capture)) == null)
            { Pause(); Console.Status.Text = "确认过期或目标已变化，未开始核验。"; return; }
            ActivateScope(window);
        }

        private void ActivateScope(IntPtr handle)
        {
            int mode = Console.Mode.SelectedIndex;
            session = new CancellationTokenSource();
            scope = mode == 0 ? new DesktopScope("演练账号", "小林", false, true, session.Token) :
                new DesktopScope(Console.Account.Text.Trim(), Console.Contact.Text.Trim(), Console.Group.Checked, false,
                    session.Token, handle, selection == null ? null : selection.Proof);
            if (privacy != null && DiagnosticPage.Allowed(scope)) Protect(scope);
            Console.Bind(scope);
            if (mode == 0) { sample = -1; Sample(false); }
            if (mode >= 2)
            {
                var selected = scope;
                if (selection != null && !selection.Valid) { Pause(); return; }
                var candidate = modules.Observers[Console.Mode.Text](selected);
                if (selected != scope || selected.Stop.IsCancellationRequested || locked)
                {
                    if (candidate != null) candidate.Dispose();
                    return;
                }
                observer = candidate;
                if (observer == null) throw new InvalidOperationException();
                var source = observer as IDesktopWindowSource;
                if (source != null && DiagnosticPage.Allowed(scope))
                {
                    Pane.Hide();
                    workspaces = new WindowWorkspaces(Console, modules, source, scope, testing,
                        () => !locked && !exiting && !stop.WaitOne(0) && selected == scope, Pause);
                    if (source is IParallelWindowSource) AddRangePage((IParallelWindowSource)source);
                }
            }
            Poll();
            Audit.Write("desktop_enabled mode=" + mode);
        }

        private void Sample(bool replace)
        {
            if (scope == null || !scope.Synthetic) return;
            if (replace)
            {
                Pane.Reset(false);
                scope = new DesktopScope(scope.Account, scope.Contact == "小林" ? "小周" : "小林", false, true, session.Token);
                sample = 1;
            }
            else sample = (sample + 1) % messages.Length;
            var frame = new ObservedChat(new Snapshot(scope.Contact, new Bubble(false, messages[sample])),
                IntPtr.Zero, ++generation, replace || active == null, null);
            bool successor = active != null && !replace;
            active = frame;
            Pane.Bind(scope, frame, () => !locked && active == frame, successor);
            Poll();
        }

        internal void Poll()
        {
            if (!testing && privacy != null && !privacyFailed && !processingPrivacy &&
                (scope == null || DiagnosticPage.Allowed(scope)) && DateTime.UtcNow >= privacyDue) RecoverPrivacy();
            picker.Expire();
            if ((frozen != null && !frozen.Valid) || (selection != null && !selection.Valid))
            {
                Pause(); Console.Status.Text = "指定窗口失焦或已重建，授权作废。请重新选窗。"; return;
            }
            if (workspaces != null) UpdateRanges();
            else if (observer != null)
            {
                var frame = selection == null ? observer.Current : null;
                if (frame != null && Console.AssistantOnly && !AssistantTarget.Valid(scope, frame)) frame = null;
                if (frame != null && revoked != null && (frame == revoked ||
                    (frame.Identity != null && revoked.Identity != null && frame.Identity.Plugin == revoked.Identity.Plugin &&
                    frame.Identity.Binding == revoked.Identity.Binding && frame.Identity.Round <= revoked.Identity.Round &&
                    frame.Identity.Revision <= revoked.Identity.Revision))) frame = null;
                if (frame != null && (frame.View == null || String.IsNullOrWhiteSpace(frame.View.Title) ||
                    (frame.Identity != null && !frame.Identity.Valid(scope)))) frame = null;
                if (frame != null && !follow.Follow(frame.Window)) frame = null;
                if (frame == null) follow.Embed();
                if (active != frame || (Pane.Current != null && Pane.Current.Stop.IsCancellationRequested))
                {
                    bool successor = Continues(active, frame);
                    active = frame;
                    if (frame == null) Pane.Reset(false);
                    else Pane.Bind(scope, frame, () => !locked && !stop.WaitOne(0) && active == frame && observer != null &&
                        (!Console.AssistantOnly || (selection != null && selection.Valid && AssistantTarget.Valid(scope, frame))) &&
                        observer.Current == frame && observer.Recheck(frame), successor);
                    if (Pane.Current == null) active = null;
                }
            }
            int managed = modules.Actions == null ? 0 : modules.Actions.Managed;
            int pending = modules.Actions == null ? 0 : modules.Actions.Pending;
            string state = scope == null ? "已暂停" : scope.Synthetic ? "离线演练 · 不外发" :
                Console.AssistantOnly && active == null ? (modules.WriteDriver == null ? "未接入微信驱动" : "微信已注册 · 身份未认证，禁止发送") :
                workspaces != null ? "正在观察 " + WindowCount + " 个窗口" :
                observer == null ? "本地工具 · 不观察" : active == null ? "等待可核对的会话" : "观察中 · 1 个会话";
            string text = state + "  |  托管 " + managed + "  ·  待办 " + pending;
            if (scope != null) Console.Status.Text = privacyNotice ?? text;
            if (tray != null && tray.Text != text) tray.Text = text;
        }

        private static bool Continues(ObservedChat before, ObservedChat after)
        {
            if (before == null || after == null || after.Baseline || before.Window != after.Window ||
                before.Identity == null || after.Identity == null) return false;
            var previous = before.Identity; var next = after.Identity;
            return previous.Plugin == next.Plugin && previous.Binding == next.Binding &&
                previous.Account == next.Account && previous.Contact == next.Contact && previous.Group == next.Group &&
                previous.Round < next.Round;
        }

        private void StopPart(Action release)
        {
            try { release(); }
            catch (Exception error) { releaseFailed = true; Audit.Write("desktop_cleanup_failed type=" + error.GetType().Name); }
        }

        private void Pause()
        {
            privacyNotice = null;
            picker.Dispose();
            if (frozen != null) { frozen.Dispose(); frozen = null; }
            selection = null;
            modules.Gate.Pause();
            active = revoked = null;
            follow.Embed();
            if (session != null) StopPart(session.Cancel);
            foreach (var range in ranges.ToArray()) StopPart(() => CloseRange(range));
            if (workspaces != null) { StopPart(workspaces.Dispose); workspaces = null; Pane.Show(); }
            if (scope != null) scope.RequestPrivacyCleanup = null;
            StopPart(() => Pane.Reset(false));
            if (modules.Actions != null) StopPart(modules.Actions.Pause);
            if (observer != null) StopPart(observer.Dispose);
            observer = null;
            Console.Bind(null);
            if (session != null) session.Dispose();
            session = null; scope = null;
            Console.Status.Text = "已暂停  ·  恢复需重新启用，已执行的操作无法撤回。";
            if (tray != null) tray.Text = "IM-Helper · 已暂停";
            Audit.Write("desktop_paused");
        }

        private void Quit()
        {
            if (exiting) return;
            if (processingPrivacy) { if (!quitPending) Pause(); quitPending = true; return; }
            exiting = true; poll.Stop(); Pause(); ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !Console.IsDisposed)
            {
                modules.ContextInvalidated -= InvalidateContext;
                if (tray != null) { SystemEvents.SessionSwitch -= SessionChanged; SystemEvents.PowerModeChanged -= PowerChanged; }
                poll.Dispose();
                if (!exiting) Pause();
                if (privacy != null) privacy.Dispose();
                if (tray != null) tray.Dispose();
                follow.Dispose(); Console.Dispose(); Menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
