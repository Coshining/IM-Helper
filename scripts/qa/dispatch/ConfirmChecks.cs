using System;

internal sealed partial class ActionChecks
{
    private enum Phase { BeforeRole, AfterRole, DuringProof }

    private static void Interleave(string name, Phase phase, Action<ActionChecks> change, bool allow = false)
    {
        using (var test = new ActionChecks(true))
        {
            var entered = false;
            var nested = false;
            int roles = Dispatch.RoleReads;
            int reads = test.main.Reads;
            Action callback = delegate {
                entered = true;
                nested = test.Validate();
                change(test);
            };
            if (phase == Phase.DuringProof) test.proof.OnConfirm = callback;
            else OnCapture = delegate {
                if (test.main.Reads - reads != 2) return;
                if (phase == Phase.BeforeRole) Dispatch.Next = callback;
                else Dispatch.Next = () => Dispatch.Next = callback;
            };
            try
            {
                bool accepted = test.Validate();
                int captures = test.main.Reads - reads;
                bool stale = test.watch.Preview == test.preview;
                bool ok = entered && !nested && accepted == allow && Dispatch.Next == null &&
                    (allow ? stale && test.proof.Calls == 2 && captures == 2 : !stale);
                Check("Confirm." + name, ok, "phase=" + phase + " entered=" + entered + " nested=" + nested +
                    " accepted=" + accepted + " priorVisible=" + stale + " checks=" + test.proof.Calls +
                    " roles=" + (Dispatch.RoleReads - roles) + " reads=" + captures + " frame=" + test.main.Frame);
            }
            finally { Dispatch.Next = null; Dispatch.Override = null; }
        }
    }

    private static void RunConfirm()
    {
        int pass = passed, fail = failed;
        Interleave("stable", Phase.AfterRole, test => { }, true);
        Interleave("roleBefore", Phase.BeforeRole, test => Dispatch.Override = "mmui::SNSWindow");
        Interleave("roleAfter", Phase.AfterRole, test => Dispatch.Override = "mmui::SNSWindow");
        Interleave("frame", Phase.AfterRole, test => test.main.Frame = 2);
        Interleave("frameTick", Phase.AfterRole, test => { test.main.Frame = 2; test.Tick(); });
        Interleave("replace", Phase.AfterRole, test => test.Replace());
        Interleave("stableProof", Phase.DuringProof, test => { }, true);
        Interleave("replaceProof", Phase.DuringProof, test => test.Replace());
        Interleave("revoke", Phase.DuringProof, test => test.proof.Revoked = true);
        Interleave("blur", Phase.DuringProof, test => Desktop.Foreground = IntPtr.Zero);
        Interleave("lock", Phase.DuringProof, test => LockCycle());
        Interleave("interrupt", Phase.DuringProof, test => test.watch.Interrupt());
        Interleave("dispose", Phase.DuringProof, test => test.watch.Dispose());
        Interleave("cover", Phase.DuringProof, test => Desktop.Layers.Insert(0,
            new Surface(5, Kind.Unknown, "cover", test.main.Area, 0)));
        Console.WriteLine("confirm pass={0} fail={1}", passed - pass, failed - fail);
    }
}
