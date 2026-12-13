using System;
using System.Drawing;
using System.Threading.Tasks;

internal sealed partial class HostChecks
{
    private void GenericRole(bool input, bool messages)
    {
        Dispatch.Override = "Qt51514QWindowIcon";
        Dispatch.Fixture.Input = input;
        Dispatch.Fixture.Messages = messages;
        int before = main.Reads;
        bool accepted = First.Revalidate(First.Generation, First.Preview);
        int reads = main.Reads - before;
        bool expected = input && messages;
        Check("qt" + (input ? "1" : "0") + (messages ? "1" : "0"),
            accepted == expected && reads == (expected ? 2 : 0), "accepted=" + accepted + " reads=" + reads);
        Dispatch.Override = null;
        Dispatch.Fixture.Input = Dispatch.Fixture.Messages = false;
    }

    private void DualFocus()
    {
        Recognizer.Frames.Add(5, ReadOnlyChecks.View("A", "independent"));
        var other = new Surface(2, Kind.Chat, "A", new Rectangle(1450, 50, 600, 640), 5);
        Desktop.Layers.Add(other);
        Tick(1100);
        var second = host.Find(other.Target.Handle);
        WaitFor(second);
        Tick(480);
        var original = First.Preview;
        var independent = second.Preview;
        if (original != Recognizer.Frames[1] || independent != Recognizer.Frames[5])
            throw new InvalidOperationException("dual fixture");
        Desktop.Foreground = other.Target.Handle;
        main.Frame = 4;
        Tick(120);
        var panel = (Sidebar)typeof(Watch).GetField("panel", Private).GetValue(First);
        bool oldVisible = panel.Visible && First.Preview == original;
        Check("otherFocusPreview", !oldVisible, "elapsed=120 oldVisible=" + oldVisible);
        bool stale = First.Revalidate(First.Generation, original);
        bool otherValid = second.Revalidate(second.Generation, independent);
        Check("otherFocus", !stale && otherValid && First.Preview == null && second.Preview == independent,
            "oldAccepted=" + stale + " currentAccepted=" + otherValid);
        int reads = main.Reads + other.Reads;
        Desktop.Foreground = IntPtr.Zero;
        Tick(480);
        Tick(480);
        int extra = main.Reads + other.Reads - reads;
        Check("bothBlur", First.Preview == null && second.Preview == null && extra == 0,
            "reads=" + extra + " previewsCleared=" + (First.Preview == null && second.Preview == null));
        Desktop.Foreground = main.Target.Handle;
        Tick(120);
        WaitFor(second);
        Tick(480);
        Check("bothRestore", First.Preview == Recognizer.Frames[4] && second.Preview == independent &&
            First.Added == 0 && second.Added == 0, "added=" + First.Added + "/" + second.Added);
    }

    private static void WaitFor(Watch watch)
    {
        var pending = (Task)typeof(Watch).GetField("pending", Private).GetValue(watch);
        if (pending == null || !pending.Wait(3000)) throw new InvalidOperationException("expected scan");
    }

    private static void RunFocus()
    {
        int previousPass = passed, previousFail = failed;
        using (var test = new HostChecks())
        {
            int reads = test.main.Reads;
            bool accepted = test.First.Revalidate(test.First.Generation, test.First.Preview);
            Check("stableTwice", accepted && test.main.Reads - reads == 2,
                "accepted=" + accepted + " reads=" + (test.main.Reads - reads));
        }
        foreach (bool input in new[] { false, true })
            foreach (bool messages in new[] { false, true })
                using (var test = new HostChecks()) test.GenericRole(input, messages);
        using (var test = new HostChecks()) test.DualFocus();
        Console.WriteLine("focus pass={0} fail={1}", passed - previousPass, failed - previousFail);
    }
}
