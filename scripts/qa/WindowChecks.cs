using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

internal sealed class WindowChecks : IDisposable
{
    private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Action<string, bool, string> Check = ReadOnlyChecks.Check;
    private readonly EventWaitHandle stop = new ManualResetEvent(false);
    private readonly Host host;
    private readonly Surface main = new Surface(1, Kind.Main, "Weixin", new Rectangle(500, 50, 600, 640), 1);
    private Watch First { get { return host.Find(main.Target.Handle); } }
    private Sidebar Panel { get { return Field<Sidebar>(First, "panel"); } }
    private bool OldShown { get { return Panel.Visible && First.Preview == Recognizer.Frames[1]; } }

    private WindowChecks()
    {
        Desktop.Layers.Clear();
        Desktop.Layers.Add(main);
        Desktop.Foreground = main.Target.Handle;
        host = new Host("Replay", stop);
    }

    private static Value Field<Value>(Watch watch, string name) where Value : class
    {
        return (Value)typeof(Watch).GetField(name, Private).GetValue(watch);
    }

    private void Tick(int elapsed = 480)
    {
        ReplayClock.UtcNow = ReplayClock.UtcNow.AddMilliseconds(elapsed);
        typeof(Host).GetMethod("Tick", Private).Invoke(host, new object[] { null, EventArgs.Empty });
        foreach (var layer in Desktop.Layers)
        {
            var watch = host.Find(layer.Target.Handle);
            if (watch == null) continue;
            var pending = Field<Task>(watch, "pending");
            if (pending != null && !pending.Wait(3000)) throw new TimeoutException();
        }
    }

    private void Prime()
    {
        Tick();
        Tick();
        if (!OldShown) throw new InvalidOperationException("initial");
    }

    private void Switch()
    {
        Prime();
        Check("T01.style", Panel.NoActivation, "noActivation=" + Panel.NoActivation);
        Desktop.Foreground = new IntPtr(99);
        Tick(120);
        Check("T01.blur", !Panel.Visible, "visible=" + Panel.Visible);
        main.Frame = 2;
        Desktop.Foreground = main.Target.Handle;
        Tick(120);
        Check("T02.focusReturn", !OldShown, "elapsed=240 oldShown=" + OldShown + " reads=" + main.Reads);
        Tick(120);
        Check("T02.beforePoll", !OldShown, "elapsed=360 oldShown=" + OldShown + " reads=" + main.Reads);
        Tick(120);
        Check("T02.changed", First.Preview == null && !Panel.Visible, "elapsed=480 visible=" + Panel.Visible);
        main.Frame = 3;
        Tick();
        Check("T02.superseded", First.Preview == null && !Panel.Visible, "visible=" + Panel.Visible);
        Tick();
        Check("T02.settled", First.Preview == Recognizer.Frames[3] && First.Added == 0 && Panel.Visible,
            "generation=" + First.Generation + " added=" + First.Added);
    }

    private void Cover()
    {
        Prime();
        var other = new Surface(7, Kind.Unknown, "other", new Rectangle(1099, 200, 60, 60), 0);
        Desktop.Layers.Insert(0, other);
        Tick();
        Check("T01.cover", First.Preview == null && !Panel.Visible && main.Reads == 2,
            "visible=" + Panel.Visible + " reads=" + main.Reads);
        Desktop.Layers.Remove(other);
        main.Frame = 4;
        Tick();
        Tick();
        Check("T02.uncover", Panel.Visible && First.Preview == Recognizer.Frames[4] && First.Added == 0,
            "added=" + First.Added);
        SystemEvents.Change(SessionSwitchReason.SessionLock);
        Tick(120);
        Check("T01.lock", First.Preview == null && !Panel.Visible, "visible=" + Panel.Visible);
        SystemEvents.Change(SessionSwitchReason.SessionUnlock);
        Tick();
        Tick();
        Check("T01.unlock", Panel.Visible && First.Added == 0, "added=" + First.Added);
        main.Area = Rectangle.Empty;
        Tick(120);
        Check("T01.minimize", First.Preview == null && !Panel.Visible, "visible=" + Panel.Visible);
        Desktop.Layers.Clear();
        Tick(1100);
        Check("T01.close", First == null, "detached=" + (First == null));
    }

    private void Multiple()
    {
        var chat = new Surface(2, Kind.Chat, "A", new Rectangle(1510, 50, 600, 640), 1);
        var separate = new Surface(3, Kind.Chat, "A", new Rectangle(500, 735, 600, 640), 5, 2);
        Desktop.Layers.AddRange(new[] { chat, separate });
        Prime();
        var second = host.Find(chat.Target.Handle);
        var third = host.Find(separate.Target.Handle);
        Check("T01.three", Desktop.Layers.All(layer => Field<Sidebar>(host.Find(layer.Target.Handle), "panel").Visible),
            "visible=" + Desktop.Layers.Count(layer => Field<Sidebar>(host.Find(layer.Target.Handle), "panel").Visible));
        main.Frame = chat.Frame = 4;
        Tick();
        Tick();
        Check("T02.otherProcess", third.Preview == Recognizer.Frames[5] && third.Added == 0 &&
            First.Preview == Recognizer.Frames[4] && second.Preview == First.Preview, "otherAdded=" + third.Added);
        Check("T02.dualDelta", First.Added + second.Added == 1,
            "expected=1 actual=" + (First.Added + second.Added) + " first=" + First.Added + " second=" + second.Added);
        int scans = First.Scans;
        for (int index = 0; index < 10; index++) Tick();
        Check("T08.steady", First.Scans == scans + 10 && First.Added == 1 && First.Preview.Rows.Length == 2,
            "scans=" + (First.Scans - scans) + " lastDelta=" + First.Added + " count=" + First.Preview.Rows.Length);
        chat.Frame = 2;
        Tick();
        Tick();
        Check("T02.captionGuard", second.Preview == null && !Field<Sidebar>(second, "panel").Visible,
            "rejected=" + (second.Preview == null));
        chat.Area = new Rectangle(1150, 50, 600, 640);
        Tick(120);
        Check("T01.leftFree", Panel.Visible && Panel.Bounds.Left == 132,
            "expectedLeft=132 visible=" + Panel.Visible + " rightBlocked=True");
    }

    private void Rebind()
    {
        Prime();
        var previous = First;
        var reused = new Surface(1, Kind.Main, "Weixin", main.Area, 4);
        Desktop.Layers[0] = reused;
        Tick(1100);
        Tick();
        Check("T02.recycled", First != previous && First.Added == 0,
            "sameWatch=" + (First == previous) + " added=" + First.Added);
        var changed = new Surface(1, Kind.Main, "Weixin", main.Area, 5, 2);
        Desktop.Layers[0] = changed;
        previous = First;
        Tick(120);
        Check("T02.pidGuard", !Panel.Visible && First.Preview == null && changed.Reads == 0,
            "visible=" + Panel.Visible + " reads=" + changed.Reads);
        Tick(1100);
        Tick();
        Check("T02.pidRebind", First != previous && First.Preview == Recognizer.Frames[5] && First.Added == 0,
            "sameWatch=" + (First == previous) + " added=" + First.Added);
    }

    private void QuickLock()
    {
        Prime();
        SystemEvents.Change(SessionSwitchReason.SessionLock);
        main.Frame = 4;
        SystemEvents.Change(SessionSwitchReason.SessionUnlock);
        Tick();
        Tick();
        Check("T02.quickLock", First.Generation > 0 && First.Added == 0,
            "expected=rebind generation=" + First.Generation + " added=" + First.Added);
    }

    private void Unrecognized()
    {
        var kind = Weixin.Classify("Qt51514QWindowIcon", "NonChatFixture");
        var other = new Surface(4, kind, "NonChatFixture", new Rectangle(1500, 50, 600, 640), 2);
        Desktop.Layers.Add(other);
        Prime();
        var candidate = host.Find(other.Target.Handle);
        Check("T01.unknownQt", other.Reads == 0,
            "kind=" + kind + " reads=" + other.Reads + " preview=" + (candidate != null && candidate.Preview != null));
    }

    private void Geometry()
    {
        foreach (int dpi in new[] { 96, 120, 144, 192 })
        {
            var work = new Rectangle(-2200, -120, 2200, 1400);
            var right = Sidebar.Place(new Rectangle(-2150, -40, 700, 640), work, dpi);
            var left = Sidebar.Place(new Rectangle(-750, -40, 700, 640), work, dpi);
            var width = 360 * dpi / 96;
            int gap = 8 * dpi / 96;
            Check("T01.dpi" + dpi, right == new Rectangle(-1450 + gap, -40, width, 640) &&
                left == new Rectangle(-750 - gap - width, -40, width, 640), "width=" + right.Width + " left=" + left.Left);
        }
        Prime();
        main.Area = new Screen().WorkingArea;
        Tick(120);
        Check("T01.maximized", Panel.Visible && Panel.Bounds.Width < 360, "expected=collapsed visible=" + Panel.Visible);
    }

    internal static void Run()
    {
        Recognizer.Frames.Add(1, ReadOnlyChecks.View("A", "x"));
        Recognizer.Frames.Add(2, ReadOnlyChecks.View("B", "y"));
        Recognizer.Frames.Add(3, ReadOnlyChecks.View("C", "z"));
        Recognizer.Frames.Add(4, ReadOnlyChecks.View("A", "x", "x"));
        Recognizer.Frames.Add(5, ReadOnlyChecks.View("A", "other"));
        using (var replay = new WindowChecks()) replay.Switch();
        using (var replay = new WindowChecks()) replay.Cover();
        using (var replay = new WindowChecks()) replay.Multiple();
        using (var replay = new WindowChecks()) replay.Rebind();
        using (var replay = new WindowChecks()) replay.QuickLock();
        using (var replay = new WindowChecks()) replay.Unrecognized();
        using (var replay = new WindowChecks()) replay.Geometry();
    }

    public void Dispose()
    {
        host.Dispose();
        stop.Dispose();
    }
}
