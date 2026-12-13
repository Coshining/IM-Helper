#if APP_CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal sealed partial class DesktopHost
    {
        private sealed class ThreeWindows : IDesktopWindowSource, IDesktopReplies, ILocalDesktopSuggestions
        {
            internal DesktopScope Scope;
            internal IntPtr Disabled;
            internal bool Closed;
            internal int Calls;
            internal readonly TaskCompletionSource<Suggestions> Pending = new TaskCompletionSource<Suggestions>();
            public ObservedChat Current { get { throw new InvalidOperationException(); } }
            public ObservedChat[] Windows { get; set; }
            public bool Recheck(ObservedChat frame) { return !Closed && Windows.Contains(frame); }
            public void Dispose() { Closed = true; }
            public void DisableWindow(IntPtr handle) { Disabled = handle; }

            internal ObservedChat Frame(int window, int number, bool baseline)
            {
                var identity = new VerifiedIdentity("fixture", Scope.Account, Scope.Contact, false, null,
                    window, number, number, Scope.Stop, () => !Closed, number);
                return new ObservedChat(new Snapshot("合成" + window, new Bubble(false, "你好")),
                    new IntPtr(window), 1, baseline, identity);
            }

            internal IDesktopObserver Open(DesktopScope value)
            {
                Scope = value;
                Windows = new[] { Frame(1, 1, true), Frame(2, 1, true), Frame(3, 1, true) };
                return this;
            }

            public Task<Suggestions> PreviewLocalAsync(DesktopTurn turn, string tone) { Calls++; return Pending.Task; }
            public Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner)
            { throw new InvalidOperationException(); }
        }

        internal static void CheckWindows(EventWaitHandle stop)
        {
            var source = new ThreeWindows();
            var modules = new DesktopModules { Replies = source, Actions = null };
            modules.Observers.Clear(); modules.Observers.Add("合成多窗", source.Open);
            using (var host = new DesktopHost(stop, modules, true))
            {
                var console = host.Console;
                console.Mode.SelectedIndex = 2; console.Account.Text = "demo"; console.Contact.Text = "fixture";
                console.Consent.Checked = true; console.Start.PerformClick();
                var windows = host.workspaces;
                AssertPrivacy(windows != null && windows.Count == 3 && host.Pane.Current == null, "three");
                var first = windows[new IntPtr(1)]; var second = windows[new IntPtr(2)]; var third = windows[new IntPtr(3)];
                first.Pane.Body.Text = "草稿甲"; second.Pane.Body.Text = "草稿乙";
                windows.Tabs.SelectedTab = third.Page;
                third.Disable.PerformClick(); host.Poll();
                AssertPrivacy(source.Disabled == new IntPtr(3) && windows.Count == 2 && third.Pane.IsDisposed &&
                    first.Pane.Body.Text == "草稿甲" && second.Pane.Body.Text == "草稿乙", "disable");
                var stopped = first.Pane.Current.Stop;
                source.Windows = new[] { source.Windows[1] }; host.Poll();
                AssertPrivacy(stopped.IsCancellationRequested && windows.Count == 1 && second.Pane.Body.Text == "草稿乙", "close");
                modules.InvalidateContext(source.Scope); host.Poll();
                AssertPrivacy(second.Pane.IsDisposed && windows.Count == 0, "workspace-revoke");
                source.Windows = new[] { source.Frame(2, 2, false) }; host.Poll();
                AssertPrivacy(windows.Count == 1 && windows[new IntPtr(2)].Pane.Body.Text == "", "workspace-successor");
                console.Pause.PerformClick();
                AssertPrivacy(source.Closed && source.Scope.Stop.IsCancellationRequested && windows.Count == 0, "workspace-stop");
            }
            long now = 0;
            source = new ThreeWindows();
            modules = new DesktopModules { Replies = source, Actions = null };
            using (var lifetime = new CancellationTokenSource())
            using (var surface = new Form { ShowInTaskbar = false, Opacity = 0 })
            using (var pane = new ReplyPane(modules, () => now))
            {
                surface.Controls.Add(pane); surface.Show();
                source.Open(new DesktopScope("demo", "fixture", false, false, lifetime.Token));
                for (int round = 1; round <= 5; round++)
                {
                    now = 1000 * (round - 1);
                    pane.Bind(source.Scope, source.Frame(1, round, false), () => true, round > 1);
                    pane.PreviewDue();
                }
                now = 4999; pane.PreviewDue(); AssertPrivacy(source.Calls == 0, "coalesce");
                now = 5000; pane.PreviewDue(); AssertPrivacy(source.Calls == 1 && !pane.Copy.Enabled, "cap");
                var old = pane.Current;
                pane.Bind(source.Scope, source.Frame(1, 6, false), () => true, true);
                source.Pending.SetResult(new Suggestions("过期", "过期", "过期", "过期")); Application.DoEvents();
                AssertPrivacy(old.Stop.IsCancellationRequested && pane.Body.Text == "" && pane.Basis.Text == "", "late-preview");
                now = 6499; pane.PreviewDue(); AssertPrivacy(source.Calls == 1, "quiet-wait");
                now = 6500; pane.PreviewDue(); AssertPrivacy(source.Calls == 2, "quiet");
            }
            Audit.Write("workspace_check_passed windows=3 source=synthetic");
        }
    }
}
#endif
