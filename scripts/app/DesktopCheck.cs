using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;

internal static class DesktopCheck
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attributes);
    [DllImport("user32.dll")] private static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    private static int passed;

    private static void Require(bool valid, string id)
    {
        if (!valid) { Audit.Write("app_check_failed id=" + id); throw new InvalidOperationException(); }
        passed++;
    }

    internal static void Run(EventWaitHandle stop)
    {
        var isolated = CreateDesktop("IMHelper_" + Guid.NewGuid().ToString("N"), IntPtr.Zero, IntPtr.Zero, 0, 0xC3, IntPtr.Zero);
        if (isolated == IntPtr.Zero) throw new InvalidOperationException();
        try
        {
            Exception failure = null;
            var worker = new Thread(delegate() {
                try
                {
                    Require(SetThreadDesktop(isolated), "isolated");
                    CheckGate();
                    VerifyHost(stop);
                }
                catch (Exception error) { failure = error; }
            }) { IsBackground = true };
            worker.SetApartmentState(ApartmentState.STA); worker.Start();
            if (!worker.Join(15000)) throw new TimeoutException();
            if (failure != null) throw failure;
            Audit.Write("app_check_passed count=" + passed + " desktop=isolated source=synthetic");
        }
        finally { CloseDesktop(isolated); }
    }

    private static void CheckGate()
    {
        uint input = 1;
        var gate = new DesktopGate(() => input);
        using (var cancel = new CancellationTokenSource())
        {
            using (var first = gate.TryEnter(DesktopPriority.Moments, cancel.Token))
            {
                Require(first.Valid && gate.TryEnter(DesktopPriority.Confirm, cancel.Token) == null && !first.Valid, "priority");
                Require(gate.TryEnter(DesktopPriority.Confirm, cancel.Token) == null, "exclusive");
            }
            using (var second = gate.TryEnter(DesktopPriority.Confirm, cancel.Token))
            {
                input++;
                Require(!second.Valid, "user");
            }
        }
    }

    private sealed class Fixture : IDesktopObserver, IDesktopReplies, IDesktopActions
    {
        internal readonly TaskCompletionSource<Suggestions> Response = new TaskCompletionSource<Suggestions>();
        internal DesktopScope Scope;
        internal int Invalidated;
        internal bool Active = true;
        public ObservedChat Current { get; private set; }
        public bool Recheck(ObservedChat chat) { return Active && chat == Current; }
        public void Dispose() { Active = false; }
        internal IDesktopObserver Open(DesktopScope scope)
        {
            Scope = scope;
            Advance(1);
            return this;
        }
        internal void Advance(int round)
        {
            var identity = new VerifiedIdentity("fixture", Scope.Account, Scope.Contact, false, null,
                1, round, round, Scope.Stop, () => Active);
            Current = new ObservedChat(new Snapshot("fixture", new Bubble(false, "你好")), IntPtr.Zero,
                round, round == 1, identity);
        }
        public Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner) { return Response.Task; }
        public int Pending { get { return 0; } }
        public int Managed { get; private set; }
        public string BlockReason(DesktopTurn turn, DesktopAction action) { return null; }
        public Task<string> ExecuteAsync(DesktopTurn turn, DesktopAction action, string body, Func<bool> recheck)
        {
            if (action == DesktopAction.Manage && recheck()) Managed = 1;
            return Task.FromResult("模拟操作");
        }
        public void Invalidate(DesktopTurn turn) { Invalidated++; Managed = 0; }
        public void Pause() { Managed = 0; }
    }

    private static void VerifyHost(EventWaitHandle stop)
    {
        var fixture = new Fixture();
        var modules = new DesktopModules { Actions = fixture, Replies = fixture };
        modules.Observers.Clear(); modules.Observers.Add("合成测试", fixture.Open);
        using (var host = new DesktopHost(stop, modules, true))
        {
            var console = host.Console;
            var pane = host.Pane;
            console.Mode.SelectedIndex = 2;
            console.Account.Text = "fixture-account"; console.Contact.Text = "fixture-contact";
            console.Start.PerformClick();
            Require(fixture.Scope == null && pane.Current == null, "consent");
            console.Consent.Checked = true; console.Start.PerformClick();
            Require(pane.Current != null && pane.Current.Verified && console.Tabs.TabCount > 2, "plugin");
            pane.Commands[DesktopAction.Manage].PerformClick();
            Require(fixture.Managed == 1, "manage");
            var previous = pane.Current;
            pane.Generate.PerformClick();
            Require(!pane.Copy.Enabled && !pane.Commands[DesktopAction.Confirm].Enabled, "pending");
            modules.InvalidateContext(new DesktopScope(fixture.Scope.Account, "other", false, false, fixture.Scope.Stop));
            Require(!previous.Stop.IsCancellationRequested, "isolation");
            modules.InvalidateContext(fixture.Scope);
            Require(previous.Stop.IsCancellationRequested && fixture.Invalidated == 1 && fixture.Managed == 0, "revoke");
            fixture.Response.SetResult(new Suggestions("stale", "old", "expired", "none"));
            Application.DoEvents(); host.Poll();
            Require(pane.Current == null && pane.Body.Text == "" && pane.Basis.Text == "" && !pane.Copy.Enabled &&
                !pane.Commands[DesktopAction.Approve].Enabled, "late");
            fixture.Advance(2); host.Poll();
            Require(pane.Current != null && pane.Body.Text != "stale", "successor");
            fixture.Active = false; pane.Commands[DesktopAction.Confirm].PerformClick();
            Require(pane.Current == null && !pane.Copy.Enabled, "recheck");
            host.Menu.Items[1].PerformClick();
            Require(fixture.Scope.Stop.IsCancellationRequested && console.Tabs.TabCount == 1, "pause");
        }
    }
}
