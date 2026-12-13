using System;

internal sealed partial class HostChecks
{
    private void Queued(bool during)
    {
        var current = First;
        var expected = current.Preview;
        int before = WindowLifetime.DestroyCount;
        int polls = Dispatch.Count;
        Action replace = delegate {
            Desktop.Layers[0] = new Surface(1, Kind.Main, "Weixin", main.Area, 1);
            Dispatch.Next = WindowLifetime.Deliver;
        };
        if (during) ActionChecks.OnCapture = replace; else replace();
        bool accepted = current.Revalidate(current.Generation, expected);
        int delivered = WindowLifetime.DestroyCount - before;
        Check(during ? "queuedDuring" : "queuedBefore", !accepted && delivered == 1 && Dispatch.Next == null,
            "polls=" + (Dispatch.Count - polls) + " notifications=" + delivered + " accepted=" + accepted);
    }

    private void ChangedRole(bool during)
    {
        int roles = Dispatch.RoleReads;
        int reads = main.Reads;
        if (during) ActionChecks.OnCapture = () => Dispatch.Override = "mmui::ChatSingleWindow";
        else Dispatch.Override = "mmui::SNSWindow";
        bool accepted = First.Revalidate(First.Generation, First.Preview);
        Dispatch.Override = null;
        Check(during ? "roleDuring" : "roleBefore", !accepted && main.Reads - reads == (during ? 1 : 0) &&
            Dispatch.RoleReads - roles == (during ? 2 : 1), "roles=" + (Dispatch.RoleReads - roles) + " accepted=" + accepted);
    }

    private void Reenter(string id, Action<HostChecks> change, bool stable)
    {
        var current = First;
        var expected = current.Preview;
        int version = current.Generation;
        bool entered = false, nested = false;
        Dispatch.Next = delegate {
            entered = true;
            nested = current.Revalidate(version, expected);
            change(this);
        };
        bool outer = current.Revalidate(version, expected);
        Check(id, entered && !nested && outer == stable && (!stable || current.Revalidate(version, expected)),
            "entered=" + entered + " nested=" + nested + " outer=" + outer);
    }

    private void FinalPoll()
    {
        var current = First;
        var expected = current.Preview;
        bool entered = false;
        ActionChecks.OnCapture = () => Dispatch.Next = () => Dispatch.Next = delegate {
            entered = true;
            main.Frame = 2;
        };
        int polls = Dispatch.Count;
        bool accepted = current.Revalidate(current.Generation, expected);
        Check("finalPoll", entered && !accepted, "polls=" + (Dispatch.Count - polls) + " frameChanged=" + entered + " accepted=" + accepted);
    }

    private static void RunDispatch()
    {
        int previousPass = passed, previousFail = failed;
        using (var test = new HostChecks()) test.Queued(false);
        using (var test = new HostChecks()) test.Queued(true);
        using (var test = new HostChecks()) test.ChangedRole(false);
        using (var test = new HostChecks()) test.ChangedRole(true);
        using (var test = new HostChecks()) test.Reenter("nested", replay => replay.Tick(120), true);
        using (var test = new HostChecks()) test.Reenter("nestedSwitch", replay => {
            replay.main.Frame = 2;
            replay.Tick(120);
        }, false);
        using (var test = new HostChecks()) test.Reenter("nestedDispose", replay => replay.First.Dispose(), false);
        using (var test = new HostChecks()) test.Reenter("nestedInterrupt", replay => replay.First.Interrupt(), false);
        using (var test = new HostChecks()) test.FinalPoll();
        Console.WriteLine("dispatch pass={0} fail={1}", passed - previousPass, failed - previousFail);
    }
}
