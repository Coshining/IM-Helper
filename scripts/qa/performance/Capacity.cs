using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace IMHelper.App
{
    internal static class Audit
    {
        internal static void Write(string message)
        {
            if (message.Contains("failed")) throw new InvalidOperationException(message);
        }
    }

    internal sealed class Field
    {
        internal string Text = "bench";
        internal int SelectedIndex = 2;
        internal bool Checked { get; set; }
    }

    internal sealed class Shell
    {
        internal readonly Field Mode = new Field(), Account = new Field(), Contact = new Field(),
            Group = new Field(), Status = new Field(), Consent = new Field { Checked = true };
        internal bool AssistantOnly { get { return false; } }
        internal bool Valid { get { throw new NotSupportedException(); } }
        internal WindowProof Proof { get { throw new NotSupportedException(); } }
        internal bool Arm(Action<IntPtr> action) { throw new NotSupportedException(); }
        internal void Picking(bool on) { throw new NotSupportedException(); }
        internal void Expire() { }
        internal void Dispose() { }
        internal void Bind(DesktopScope scope) { }
        internal void Embed() { }
        internal bool Follow(IntPtr window) { return window != IntPtr.Zero; }
        internal DesktopTurn Current { get; private set; }
        internal void Reset(bool clear) { Current = null; }
        internal void Bind(DesktopScope scope, ObservedChat view, Func<bool> verify, bool successor)
        {
            if (!verify()) throw new InvalidOperationException();
            Current = new DesktopTurn(scope, view.Window, view.Generation, view.View, scope.Stop, true);
        }
    }

    internal sealed class Reader : IDesktopObserver
    {
        public ObservedChat Current { get; private set; }
        internal Reader(DesktopScope scope, int handle)
        {
            Current = new ObservedChat(new Snapshot(scope.Contact,new Bubble(false,"fixture")),new IntPtr(handle),1,true,null);
        }
        public bool Recheck(ObservedChat frame) { return frame == Current; }
        public void Dispose() { Current = null; }
    }

    internal sealed class Modules
    {
        internal readonly DesktopGate Gate = new DesktopGate(() => 1u);
        internal readonly Dictionary<string,Func<DesktopScope,IDesktopObserver>> Observers =
            new Dictionary<string,Func<DesktopScope,IDesktopObserver>>();
        internal Modules Actions { get { return null; } }
        internal int Managed { get { throw new NotSupportedException(); } }
        internal int Pending { get { throw new NotSupportedException(); } }
        internal object WriteDriver { get { return null; } }
        internal void Pause() { throw new NotSupportedException(); }
    }

    internal sealed partial class DesktopHost : IDisposable
    {
        private readonly Shell Console = new Shell(), Pane = new Shell(), follow = new Shell(), picker = new Shell();
        private Shell frozen = null, selection = null;
        private readonly Field tray = null;
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private readonly Modules modules = new Modules();
        private bool locked = false;
        private int sample;
        private CancellationTokenSource session;
        private DesktopScope scope;
        private IDesktopObserver observer;
        private ObservedChat active, revoked;
        private void Sample(bool replace) { throw new NotSupportedException(sample.ToString()); }
        private void Guard(Action action) { throw new NotSupportedException(); }
        private void Selected(IntPtr window) { throw new NotSupportedException(); }
        private static class AssistantTarget
        {
            internal static bool Valid(DesktopScope selected, ObservedChat view) { throw new NotSupportedException(); }
        }

        internal void Measure(Samples samples, int round)
        {
            int opened = 0;
            var contacts = new HashSet<string>();
            modules.Observers[Console.Mode.Text] = selected => new Reader(selected, ++opened);
            var elapsed = Stopwatch.StartNew();
            for (int index = 1; index <= 3; index++)
            {
                Console.Contact.Text = "chat" + index;
                Start(); Poll();
                if (Pane.Current != null) contacts.Add(Pane.Current.Scope.Contact);
            }
            elapsed.Stop();
            if (scope == null || Pane.Current == null || opened == 0) throw new InvalidOperationException("no session");
            samples.Add("capacity", round, elapsed.Elapsed.TotalMilliseconds, opened == 3 && contacts.Count == 3, 0,
                "requests=3 opened=" + opened + " contacts=" + contacts.Count + " last=" + scope.Contact);
            var old = scope.Stop;
            var reader = observer;
            bool valid;
            using (var lease = modules.Gate.TryEnter(DesktopPriority.Managed,old))
            {
                if (lease == null || !lease.Valid) throw new InvalidOperationException("inactive control");
                elapsed.Restart();
                Pause();
                elapsed.Stop();
                valid = lease.Valid;
            }
            using (var next = modules.Gate.TryEnter(DesktopPriority.Managed,old))
            {
                bool ok = !valid && old.IsCancellationRequested && next == null && reader.Current == null &&
                    Pane.Current == null && scope == null && observer == null;
                samples.Add("hostPause",round,elapsed.Elapsed.TotalMilliseconds,ok,0,
                    "valid=" + valid + " cancelled=" + old.IsCancellationRequested + " next=" + (next != null));
            }
        }
        public void Dispose() { stop.Dispose(); }
    }
}
