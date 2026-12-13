using System;

internal sealed partial class ActionChecks
{
    private sealed class Proof : IObservationBinding
    {
        private Surface original;
        private int version;
        private Snapshot view;
        internal int Calls;
#if CONFIRM
        internal Action OnConfirm;
#endif
        public bool Revoked { get; set; }

        internal void Bind(Surface surface, int generation, Snapshot snapshot)
        {
            original = surface;
            version = generation;
            view = snapshot;
        }

        public bool IsCurrent(Target target, int generation, Snapshot snapshot)
        {
            Calls++;
#if CONFIRM
            if (Calls == 2 && OnConfirm != null) OnConfirm();
#endif
            return !Revoked && Desktop.Layers.Contains(original) && ReferenceEquals(original.Target, target) &&
                version == generation && ReferenceEquals(view, snapshot);
        }
    }

    private readonly Proof proof = new Proof();
    private bool Validate() { return watch.Revalidate(generation, preview); }
    private void Replace() { Desktop.Layers[0] = new Surface(1, Kind.Main, "Weixin", main.Area, 1); }

    private static void Bound(string name, Action<ActionChecks> prepare, bool allow = false, int notifications = 0)
    {
        using (var test = new ActionChecks(true))
        {
            int before = WindowLifetime.DestroyCount;
            int reads = 0;
            OnCapture = delegate {
                if (test.inTick) { test.tickReads++; return; }
                reads++;
                if (test.during != null) test.during(reads);
            };
            try
            {
                prepare(test);
                bool accepted = test.Validate();
                int delivered = WindowLifetime.DestroyCount - before;
                bool ok = accepted == allow && delivered == notifications && Dispatch.Next == null &&
                    (!allow || (reads == 2 && test.proof.Calls > 0));
                Check("Binding." + name, ok, "accepted=" + accepted + " reads=" + reads + " checks=" + test.proof.Calls +
                    " notifications=" + delivered + " queued=" + (Dispatch.Next != null) +
                    " original=" + Desktop.Layers.Contains(test.main) + " tickReads=" + test.tickReads);
            }
            finally
            {
                Dispatch.Next = null;
                Dispatch.Override = null;
                Dispatch.Fixture.Input = Dispatch.Fixture.Messages = false;
            }
        }
    }

    private Action<int> during;
    private bool inTick;
    private int tickReads;

    private static void Reuse()
    {
        Bound("unposted", test => test.Replace());
        Bound("queued", test => { test.Replace(); Dispatch.Next = WindowLifetime.Deliver; }, false, 1);
        Bound("delivered", test => { test.Replace(); WindowLifetime.Deliver(); }, false, 1);
        Bound("replaceFirst", test => test.during = read => { if (read == 1) test.Replace(); });
        Bound("replaceLast", test => test.during = read => { if (read == 2) test.Replace(); });
        Bound("replaceLastQueued", test => test.during = read => {
            if (read == 2) { test.Replace(); Dispatch.Next = WindowLifetime.Deliver; }
        }, false, 1);
        Bound("replaceLastDelivered", test => test.during = read => {
            if (read == 2) { test.Replace(); WindowLifetime.Deliver(); }
        }, false, 1);
        Bound("revoked", test => test.proof.Revoked = true);
        foreach (int frame in new[] { 1, 2 })
            Bound("revoke" + frame, test => test.during = read => { if (read == frame) test.proof.Revoked = true; });
    }

    private void Refresh(bool session)
    {
        if (session) LockCycle();
        main.Frame = 2;
        Tick();
        Tick();
        bool prior = Validate();
        var fresh = watch.Preview;
        bool accepted = fresh == Recognizer.Frames[2] && watch.Revalidate(watch.Generation, fresh);
        Check(session ? "Binding.lockOldProof" : "Binding.switchOldProof", !prior && fresh == Recognizer.Frames[2] && !accepted,
            "old=" + prior + " freshWithOldProof=" + accepted);
        Tick();
        Tick();
        fresh = watch.Preview;
        proof.Bind(main, watch.Generation, fresh);
        accepted = fresh == Recognizer.Frames[2] && watch.Revalidate(watch.Generation, fresh);
        Check(session ? "Binding.lockFresh" : "Binding.switchFresh", accepted && !Validate(), "accepted=" + accepted);
    }

    private static void RunBinding()
    {
        int pass = passed, fail = failed;
        using (var test = new ActionChecks())
        {
            bool shown = test.watch.RevalidatePreview(test.generation, test.preview);
            bool accepted = test.Validate();
            Check("Binding.previewOnly", shown && !accepted, "preview=" + shown + " accepted=" + accepted);
        }
        Bound("stable", test => { }, true);
        Bound("qt", test => {
            Dispatch.Override = "Qt51514QWindowIcon";
            Dispatch.Fixture.Input = Dispatch.Fixture.Messages = true;
        }, true);
        Bound("role", test => test.during = read => Dispatch.Override = "mmui::SNSWindow");
        Bound("blur", test => test.during = read => { if (read == 2) Desktop.Foreground = IntPtr.Zero; });
        bool entered = false, nested = false;
        int tickReads = 0;
        Bound("outer", test => Dispatch.Next = delegate {
            entered = true;
            nested = test.Validate();
            test.inTick = true;
            try { test.Tick(); }
            finally { test.inTick = false; }
            tickReads = test.tickReads;
        }, true);
        Check("Binding.nested", entered && !nested && tickReads == 1, "entered=" + entered + " nested=" + nested + " tickReads=" + tickReads);
        Reuse();
        using (var test = new ActionChecks(true)) test.Refresh(false);
        using (var test = new ActionChecks(true)) test.Refresh(true);
        Console.WriteLine("binding pass={0} fail={1}", passed - pass, failed - fail);
#if CONFIRM
        RunConfirm();
#endif
    }
}
