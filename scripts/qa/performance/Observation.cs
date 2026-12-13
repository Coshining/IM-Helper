using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;

internal class ApplicationContext : IDisposable
{
    internal void ExitThread() { throw new InvalidOperationException(); }
    protected virtual void Dispose(bool disposing) { }
    public void Dispose() { Dispose(true); }
}
internal sealed class OfflineTimer : IDisposable
{
    internal int Interval { get; set; }
    internal event EventHandler Tick;
    internal static OfflineTimer Active { get; private set; }
    internal void Start() { Active = this; }
    internal void Stop() { Active = null; }
    internal void Fire() { Tick(this, EventArgs.Empty); }
    public void Dispose() { Stop(); }
}
internal sealed class WindowLifetime : IDisposable
{
    internal WindowLifetime(Target target) { Active = true; }
    internal bool Active { get; private set; }
    internal static bool SameProcess(Target target) { return Desktop.Layers.Any(item => item.Target == target); }
    public void Dispose() { Active = false; }
}
internal sealed partial class Weixin
{
    internal Weixin() { }
    internal Weixin(Target target) { throw new NotSupportedException(); }
    internal Target Resolve() { throw new NotSupportedException(); }
}
internal sealed partial class Sidebar : IDisposable
{
    private float scale;
    private bool collapsed, expanded = false;
    private Rectangle edge;
    private string status;
    internal Sidebar(Timeline state, string source) { }
    internal Rectangle Bounds { get; private set; }
    internal bool Visible { get; private set; }
    internal IntPtr Handle { get { throw new NotSupportedException(); } }
    internal bool InvokeRequired { get { return false; } }
    private void Show() { Visible = true; }
    internal void Hide() { Visible = false; }
    private void Invalidate() { if (collapsed || status == null) throw new InvalidOperationException(); }
    public void Dispose() { Hide(); }
}
internal sealed class Observation
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Watch[] watches;
    private readonly Sidebar[] bars;
    private readonly OfflineTimer timer = OfflineTimer.Active;
    private double next;

    private Observation(Host host)
    {
        timer.Fire();
        watches = Desktop.Layers.Select(layer => host.Find(layer.Target.Handle)).ToArray();
        var panel = typeof(Watch).GetField("panel",BindingFlags.NonPublic | BindingFlags.Instance);
        bars = watches.Select(watch => (Sidebar)panel.GetValue(watch)).ToArray();
        next = clock.Elapsed.TotalMilliseconds + timer.Interval;
        for (int attempt = 0; attempt < 15 && !bars.All(bar => bar.Visible); attempt++) Step();
        if (!bars.All(bar => bar.Visible)) throw new InvalidOperationException("prime");
        Console.WriteLine("readonly=1 watches=3 timerMs=" + timer.Interval + " dpi=96 work=2560x1400");
    }

    private void Step()
    {
        int sleep = (int)Math.Ceiling(next - clock.Elapsed.TotalMilliseconds);
        if (sleep > 0) Thread.Sleep(sleep);
        next = clock.Elapsed.TotalMilliseconds + timer.Interval;
        timer.Fire();
    }

    private bool Match(int index)
    {
        var layer = Desktop.Layers[index];
        var area = layer.Area;
        return bars[index].Visible && bars[index].Bounds == new Rectangle(area.Right+8,area.Top,360,area.Height) &&
            watches[index].Preview == Recognizer.Frames[layer.Frame];
    }

    private void Measure(Samples samples, int round, bool drag)
    {
        int offset = (round * 37) % 110;
        Thread.Sleep(offset);
        foreach (var layer in Desktop.Layers)
        {
            if (drag) layer.Area.Offset(round % 2 == 1 ? 30 : -30,0);
            else layer.Frame = (byte)((layer.Frame + 3) % 6);
        }
        double start = clock.Elapsed.TotalMilliseconds;
        var elapsed = new double[3];
        int ticks = 0;
        do
        {
            Step(); ticks++;
            for (int index = 0; index < 3; index++)
                if (elapsed[index] == 0 && Match(index)) elapsed[index] = clock.Elapsed.TotalMilliseconds - start;
        } while (elapsed.Contains(0.0) && ticks < 25);
        bool ok = !elapsed.Contains(0.0) && Enumerable.Range(0,3).All(Match);
        string metric = drag ? "align" : "recognize";
        int limit = drag ? 200 : 2000;
        for (int index = 0; index < 3; index++)
            samples.Add(metric + (index+1),round,elapsed[index],elapsed[index] > 0,limit,"offset=" + offset);
        samples.Add(metric,round,ok ? elapsed.Max() : clock.Elapsed.TotalMilliseconds-start,ok,limit,"ticks=" + ticks);
        if (!ok) throw new InvalidOperationException("watch timeout");
    }

    private static void Main(string[] args)
    {
        for (byte index=0; index<3; index++)
        {
            string title = "chat" + index;
            var area = new Rectangle(index==1 ? 1220 : 30,index==2 ? 720 : 20,640,600);
            Desktop.Layers.Add(new Surface(index+1,Kind.Chat,title,area,index));
            Recognizer.Frames[index] = new Snapshot(title,new Bubble(false,"first"));
            Recognizer.Frames[(byte)(index+3)] = new Snapshot(title,new Bubble(false,"second"));
        }
        Desktop.Foreground = new IntPtr(1);
        using (var samples = new Samples(args[0]))
        using (var stop = new ManualResetEvent(false))
        using (var host = new Host("Weixin",stop))
        {
            var run = new Observation(host);
            for (int round = 1; round <= Int32.Parse(args[1]); round++)
            {
                run.Measure(samples,round,true);
                run.Measure(samples,round,false);
            }
        }
    }
}
