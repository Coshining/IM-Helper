using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class HostChecks : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int passed;
    private static int failed;
    private readonly ManualResetEvent stop = new ManualResetEvent(false);
    private readonly Host host;
    private readonly Surface main = new Surface(1, Kind.Main, "Weixin", new Rectangle(300, 50, 600, 640), 1);
    private readonly Dictionary<IntPtr, Sidebar> edges;
    private Watch First { get { return host.Find(main.Target.Handle); } }

    private HostChecks()
    {
        Desktop.Layers.Clear();
        Desktop.Layers.Add(main);
        Desktop.Foreground = main.Target.Handle;
        host = new Host("Replay", stop);
        edges = (Dictionary<IntPtr, Sidebar>)typeof(Host).GetField("edges", Private).GetValue(host);
        Tick(480);
        Tick(480);
        if (First.Preview == null) throw new InvalidOperationException("prime");
    }

    private void Tick(int elapsed)
    {
        ReplayClock.UtcNow = ReplayClock.UtcNow.AddMilliseconds(elapsed);
        typeof(Host).GetMethod("Tick", Private).Invoke(host, new object[] { null, EventArgs.Empty });
        var pending = (Task)typeof(Watch).GetField("pending", Private).GetValue(First);
        if (pending != null && !pending.Wait(3000)) throw new TimeoutException();
    }

    private static void Check(string id, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine("{0} Host.{1} {2}", ok ? "PASS" : "FAIL", id, detail);
    }

    private void Fold()
    {
        var original = main.Area;
        main.Area = new Screen().WorkingArea;
        int before = main.Reads;
        Tick(120);
        Sidebar edge;
        edges.TryGetValue(main.Target.Handle, out edge);
        bool visible = edge != null && edge.Visible && !edge.IsDisposed;
        Check("fold", visible && edge.NoActivation && edge.Bounds == new Rectangle(2492, 56, 68, 40) &&
            First.Preview == null && main.Reads == before, "visible=" + visible + " extraReads=" + (main.Reads - before));
        var click = typeof(Sidebar).GetMethod("OnClick", Private);
        if (visible) click.Invoke(edge, new object[] { EventArgs.Empty });
        bool expanded = visible && edge.Bounds == new Rectangle(2275, 56, 285, 105);
        if (visible) click.Invoke(edge, new object[] { EventArgs.Empty });
        Check("toggle", expanded && edge.Bounds == new Rectangle(2492, 56, 68, 40), "expanded=" + expanded);
        Desktop.Foreground = IntPtr.Zero;
        Tick(120);
        Check("foldBlur", visible && edge.IsDisposed && edges.Count == 0, "edges=" + edges.Count);
        Desktop.Foreground = main.Target.Handle;
        Tick(120);
        main.Area = original;
        Tick(120);
        Tick(480);
        Check("restore", edges.Count == 0 && First.Preview != null && First.Added == 0, "edges=" + edges.Count);
    }

    private void Notify(bool during)
    {
        var watch = First;
        var preview = watch.Preview;
        int generation = watch.Generation;
        int events = WindowLifetime.DestroyCount;
        Desktop.Layers[0] = new Surface(1, Kind.Main, "Weixin", main.Area, 1);
        if (during) ActionChecks.OnCapture = WindowLifetime.Deliver;
        bool accepted = watch.Revalidate(generation, preview);
        ActionChecks.OnCapture = delegate { };
        int firstCount = WindowLifetime.DestroyCount - events;
        if (!during) WindowLifetime.Deliver();
        bool retry = watch.Revalidate(generation, preview);
        int delivered = WindowLifetime.DestroyCount - events;
        Console.WriteLine("trace phase={0} firstEvents={1} initialAccepted={2} finalEvents={3} retryAccepted={4}",
            during ? "during" : "after", firstCount, accepted, delivered, retry);
        if (during) Check("during", firstCount == 1 && !accepted && !retry, "accepted=" + accepted);
        else Check("after", firstCount == 0 && delivered == 1 && !retry && watch.Preview == null,
            "retryAccepted=" + retry);
    }

    internal static bool Run()
    {
        using (var test = new HostChecks()) test.Fold();
        using (var test = new HostChecks()) test.Notify(true);
        using (var test = new HostChecks()) test.Notify(false);
        Console.WriteLine("host pass={0} fail={1}", passed, failed);
#if DISPATCH
        RunDispatch();
#endif
#if DOUBLE_CHECK
        RunFocus();
#endif
        return failed == 0;
    }

    public void Dispose()
    {
        ActionChecks.OnCapture = delegate { };
        host.Dispose();
        stop.Dispose();
    }
}
