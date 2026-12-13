using System;
using System.IO;
using System.IO.Compression;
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
                    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                    CheckGate();
                    CheckSelection();
                    CheckRestricted();
                    CheckDiagnostics();
                    CheckPositions();
                    DesktopHost.CheckPrivacy(stop);
                    DesktopHost.CheckWindows(stop);
                    VerifyHost(stop);
                }
                catch (Exception error)
                {
                    var trace = new System.Diagnostics.StackTrace(error);
                    for (int index = 0; index < Math.Min(10, trace.FrameCount); index++)
                        Audit.Write("app_check_failed method=" + trace.GetFrame(index).GetMethod().Name);
                    failure = error;
                }
            }) { IsBackground = true };
            worker.SetApartmentState(ApartmentState.STA); worker.Start();
            if (!worker.Join(30000)) throw new TimeoutException();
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

    private static void CheckSelection()
    {
        int registrations = 0, reads = 0, callbacks = 0;
        int clock = 0;
        var target = new IntPtr(101);
        var other = new IntPtr(102);
        IntPtr chosen = IntPtr.Zero;
        var foreground = target;
        using (var picker = new WindowPicker((number, key) => ++registrations == 1, number => registrations--,
            () => { reads++; return foreground; }, () => clock))
        {
            Action<IntPtr> accept = value => { callbacks++; chosen = value; };
            Require(picker.Arm(accept) && !picker.Arm(accept), "one-hotkey");
            picker.Select(++clock); picker.Select(clock);
            Require(chosen == target && registrations == 0 && reads == 1 && callbacks == 1, "select-once");
            picker.Arm(accept); clock += 15000; picker.Expire();
            Require(chosen == IntPtr.Zero && registrations == 0 && reads == 1, "timeout");
            picker.Arm(accept); picker.Dispose(); picker.Select(++clock);
            Require(registrations == 0 && reads == 1 && callbacks == 2, "cancel");
            picker.Arm(accept); picker.Select(clock - 1);
            Require(reads == 1 && chosen == IntPtr.Zero && registrations == 0, "prior-message");
            picker.Arm(accept); clock += 500; picker.Select(clock - 300);
            Require(reads == 1 && chosen == IntPtr.Zero && registrations == 0, "queued-message");
            int identityReads = 0;
            Action<IntPtr> confirm = value => { if (value != IntPtr.Zero) identityReads++; };
            picker.Arm(accept); picker.Select(++clock);
            Require(chosen == target && identityReads == 0, "freeze-no-access");
            picker.Arm(confirm, chosen); foreground = other; picker.Select(++clock);
            Require(identityReads == 0 && registrations == 0, "changed-before-confirm");
            foreground = target; picker.Select(++clock);
            Require(identityReads == 0, "no-rebind");
            picker.Arm(confirm, target); picker.Select(++clock);
            Require(identityReads == 1 && registrations == 0, "confirm-original");
        }
        int processReads = 0, lifetimeChecks = 0;
        Func<IntPtr, Selection> capture = window => {
            processReads++;
            return new Selection(window, () => foreground, () => { lifetimeChecks++; return true; });
        };
        using (var waiting = new WindowCandidate(target, () => foreground))
        {
            for (int tick = 0; tick < 125; tick++) if (!waiting.Valid) throw new InvalidOperationException();
            Require(processReads == 0 && lifetimeChecks == 0, "f8-poll-no-process");
            waiting.Changed(other); waiting.Changed(target);
            Require(waiting.Confirm(target, capture) == null && processReads == 0 && lifetimeChecks == 0, "f8-switch-no-process");
        }
        var cancelled = new WindowCandidate(target, () => foreground);
        cancelled.Dispose();
        Require(cancelled.Confirm(target, capture) == null && processReads == 0 && lifetimeChecks == 0, "f8-cancel-no-process");
        using (var waiting = new WindowCandidate(target, () => foreground))
            Require(waiting.Confirm(IntPtr.Zero, capture) == null && processReads == 0, "f8-timeout-no-process");
        using (var waiting = new WindowCandidate(target, () => foreground))
            Require(waiting.Confirm(other, capture) == null && processReads == 0, "f9-other-no-process");
        using (var waiting = new WindowCandidate(target, () => other))
            Require(waiting.Confirm(target, capture) == null && processReads == 0, "f9-focus-no-process");
        using (var waiting = new WindowCandidate(target, () => foreground))
        {
            var selection = waiting.Confirm(target, capture);
            Require(selection != null && processReads == 1 && lifetimeChecks == 1, "f9-only-process");
            waiting.Changed(other); waiting.Changed(target);
            Require(!selection.Valid && lifetimeChecks == 1, "focus-lost-no-rebind");
        }
        bool alive = true;
        using (var selection = new Selection(target, () => target, () => alive))
        {
            alive = false; Require(!selection.Valid, "destroy");
            alive = true; Require(!selection.Valid, "recycled");
        }
    }

    private static void CheckDiagnostics()
    {
        string root = Path.Combine(Audit.Root, "fixture-" + Guid.NewGuid().ToString("N"));
        string logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName;
        File.WriteAllText(Path.Combine(logs, "observer.log"), "fixture-secret");
        File.WriteAllText(Path.Combine(logs, "private.log"), "fixture-other");
        using (var stop = new CancellationTokenSource())
        {
            var scope = new DesktopScope("fixture", "peer", false, false, stop.Token);
            int confirmations = 0;
            string reviewed = null;
            using (var page = new DiagnosticPage(scope, root, (owner, text) => {
                reviewed = text;
                if (++confirmations == 3) stop.Cancel();
                return confirmations > 1;
            }))
            {
                Require(page.Details.ReadOnly && page.Details.Text.Contains("observer.log") &&
                    !page.Details.Text.Contains("private.log") && !page.Details.Text.Contains("fixture-secret"), "diagnostic-preview");
                page.Export.PerformClick();
                Require(confirmations == 1 && Directory.GetFiles(logs, "*.zip").Length == 0, "diagnostic-cancel");
                page.Export.PerformClick();
                var packages = Directory.GetFiles(logs, "*.zip");
                Require(packages.Length == 1 && page.Status.Text.Contains("logs/") && !page.Status.Text.Contains(root), "diagnostic-path");
                using (var archive = ZipFile.OpenRead(packages[0]))
                using (var reader = new StreamReader(archive.GetEntry("diagnostic-preview.txt").Open()))
                    Require(archive.Entries.Count == 2 && reviewed == reader.ReadToEnd(), "diagnostic-approved-preview");
                page.Export.PerformClick();
                Require(confirmations == 3 && Directory.GetFiles(logs, "*.zip").Length == 1, "diagnostic-revoked");
            }
        }
    }

    private static void CheckRestricted()
    {
        var modules = new DesktopModules();
        int opened = 0;
        modules.Pages.Clear();
        modules.Pages.Add("微信设备", scope => { opened++; return new Label(); });
        modules.Pages.Add("其他工具", scope => { opened += 100; return new Label(); });
        using (var console = new ConsoleWindow(modules))
        using (var stop = new CancellationTokenSource())
        {
            var handle = new IntPtr(101);
            var proof = new WindowProof(handle, 42, 17, 200, 1, stop.Token, () => !stop.IsCancellationRequested);
            var selected = new DesktopScope("fixture", "文件传输助手", false, false, stop.Token, handle, proof);
            console.Bind(selected);
            Require(console.Tabs.TabCount == 2 && !console.Tabs.TabPages.Contains(console.Session) &&
                console.Tabs.TabPages[1].Text == "微信设备" && opened <= 1, "restricted-pages");
            stop.Cancel();
            Require(selected.SelectedWindow.Lost.IsCancellationRequested && !proof.Valid(), "selection-revoked");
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
                1, round, round, Scope.Stop, () => Active, round);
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

    private static void CheckPositions()
    {
        using (var lifetime = new CancellationTokenSource())
        {
            var modules = new DesktopModules();
            int count = 0;
            modules.Observed += delegate { count++; };
            var scope = new DesktopScope("fixture", "peer", false, false, lifetime.Token);
            Func<int, int, long, ObservedChat> frame = (window, round, position) => {
                var proof = new VerifiedIdentity("fixture", scope.Account, scope.Contact, false, null,
                    window, round, round, lifetime.Token, () => true, position);
                return new ObservedChat(new Snapshot("peer", new Bubble(false, "你好")), new IntPtr(window), round, false, proof);
            };
            using (var left = new ReplyPane(modules))
            using (var right = new ReplyPane(modules))
            {
                modules.Actions = new Fixture();
                left.Bind(scope, frame(1, 2, 15), () => true, false);
                right.Bind(scope, frame(2, 3, 15), () => true, false);
                Require(count == 1 && left.Current != null && right.Current != null && right.Incoming.Text.EndsWith("你好") &&
                    left.Incoming.Text.EndsWith("你好") && left.Body.Text == "" && right.Body.Text != "", "dual-display");
                Require(left.Commands[DesktopAction.Manage].Enabled && !right.Commands[DesktopAction.Manage].Enabled, "single-owner");
                var ahead = frame(2, 4, 16);
                right.Bind(scope, new ObservedChat(ahead.View, ahead.Window, ahead.Generation, true, ahead.Identity), () => true, false);
                Require(count == 1 && modules.OwnsPosition(left.Current) && !modules.OwnsPosition(right.Current), "baseline-first");
                left.Bind(scope, frame(1, 3, 16), () => true, true);
                Require(count == 2 && modules.OwnsPosition(left.Current) && !modules.OwnsPosition(right.Current), "continuous-live");
                right.Bind(scope, frame(2, 4, 16), () => true, false);
                Require(count == 2 && !right.Commands[DesktopAction.Manage].Enabled, "no-baseline-replay");
                right.Bind(scope, frame(2, 5, 17), () => true, false);
                Require(count == 3 && right.Commands[DesktopAction.Manage].Enabled && !modules.OwnsPosition(left.Current), "same-text-new-position");
                left.Bind(scope, frame(1, 5, 14), () => true, false);
                Require(count == 3 && !left.Commands[DesktopAction.Confirm].Enabled, "older-position");
                left.Bind(scope, frame(1, 6, 0), () => true, false);
                Require(count == 3 && left.Copy.Enabled && !left.Commands[DesktopAction.Manage].Enabled, "no-anchor");
            }
        }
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
            pane.Body.Text = "离线复验正文";
            Require(pane.Commands[DesktopAction.Confirm].Enabled, "ready-before-recheck");
            fixture.Active = false; pane.Commands[DesktopAction.Confirm].PerformClick();
            Require(pane.Current == null && !pane.Copy.Enabled, "recheck");
            host.Menu.Items[1].PerformClick();
            Require(fixture.Scope.Stop.IsCancellationRequested && console.Tabs.TabCount == 1, "pause");
        }
    }
}
