using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class Host : ApplicationContext
{
    private readonly Dictionary<IntPtr, Watch> watches = new Dictionary<IntPtr, Watch>();
    private readonly Dictionary<IntPtr, Sidebar> edges = new Dictionary<IntPtr, Sidebar>();
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 120 };
    private readonly EventWaitHandle stop;
    private readonly IWindowSource source;
    private readonly bool assistantOnly;
    private readonly PairCheck pair;
    private readonly Demo demo;
    private DateTime refresh;
    private volatile bool locked;
    private int interrupted;
    private bool disposed;

    internal Watch Find(IntPtr handle)
    {
        Watch watch;
        return watches.TryGetValue(handle, out watch) ? watch : null;
    }

    internal Host(string mode, EventWaitHandle stop)
    {
        this.stop = stop;
        if (mode == "PairCheck") pair = new PairCheck();
        assistantOnly = mode == "Assistant" || pair != null;
        if (mode == "Demo") { demo = new Demo(); source = demo; }
        else source = new Weixin();
        SystemEvents.SessionSwitch += SessionChanged;
        timer.Tick += Tick;
        timer.Start();
        Audit.Write("started mode=" + mode);
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs change)
    {
        Interlocked.Exchange(ref interrupted, 1);
        locked = change.Reason != SessionSwitchReason.SessionUnlock &&
            change.Reason != SessionSwitchReason.ConsoleConnect;
    }

    private void Discover()
    {
        var targets = source.Discover().Where(item => item.Kind != Kind.Unknown &&
            (!assistantOnly || item.IsAssistant)).ToDictionary(item => item.Handle);
        foreach (var entry in watches.ToArray())
        {
            Target current;
            if (targets.TryGetValue(entry.Key, out current) && entry.Value.CanReuse(current)) continue;
            RemoveEdge(entry.Key);
            entry.Value.Dispose();
            watches.Remove(entry.Key);
            Audit.Write("detached active=" + watches.Count);
        }
        foreach (var item in targets.Values)
        {
            if (watches.ContainsKey(item.Handle)) continue;
            watches.Add(item.Handle, new Watch(item, demo != null));
            Audit.Write("candidate active=" + watches.Count);
        }
    }

    private void RemoveEdge(IntPtr handle)
    {
        Sidebar edge;
        if (!edges.TryGetValue(handle, out edge)) return;
        edge.Dispose();
        edges.Remove(handle);
    }

    private void Tick(object sender, EventArgs args)
    {
        if (stop.WaitOne(0) || (demo != null && demo.IsDisposed) || (pair != null && pair.Finished))
        {
            timer.Stop(); ExitThread(); return;
        }
        if (Interlocked.Exchange(ref interrupted, 0) != 0 || locked)
        {
            foreach (var handle in edges.Keys.ToArray()) RemoveEdge(handle);
            foreach (var watch in watches.Values) watch.Interrupt();
            if (locked) return;
        }
        if (DateTime.UtcNow >= refresh)
        {
            refresh = DateTime.UtcNow.AddSeconds(1);
            Discover();
        }
        if (demo != null) demo.UpdateFrame();
        var foreground = Desktop.GetForegroundWindow();
        var areas = watches.Keys.ToDictionary(handle => handle, Desktop.Bounds);
        var slots = new List<Rectangle>();
        foreach (var entry in watches.OrderByDescending(item => item.Key == foreground))
        {
            var area = areas[entry.Key];
            var panel = Rectangle.Empty;
            var watch = entry.Value;
            if (area.IsEmpty || (demo == null && !watches.ContainsKey(foreground)) || !watch.CanReuse(watch.Target))
            {
                RemoveEdge(entry.Key);
                watch.Interrupt();
                continue;
            }
            int dpi = Desktop.GetDpiForWindow(entry.Key);
            var work = Screen.FromRectangle(area).WorkingArea;
            panel = Sidebar.Place(area, work, dpi, areas.Values.Concat(slots));
            if (panel.IsEmpty && pair == null && foreground == entry.Key)
            {
                watch.Interrupt();
                Sidebar edge;
                if (!edges.TryGetValue(entry.Key, out edge))
                    edges.Add(entry.Key, edge = new Sidebar(new Timeline(), "折叠"));
                edge.Fold(Rectangle.Intersect(area, work), dpi);
                continue;
            }
            RemoveEdge(entry.Key);
            if (!panel.IsEmpty) slots.Add(panel);
            if (pair != null && (entry.Key != foreground || watches.Count != 1 || panel.IsEmpty))
            {
                watch.Interrupt();
                continue;
            }
            watch.Tick(area, panel, demo == null ? null : demo.Frame);
            if (pair != null) pair.Check(watch, panel);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            SystemEvents.SessionSwitch -= SessionChanged;
            timer.Dispose();
            foreach (var edge in edges.Values) edge.Dispose();
            foreach (var watch in watches.Values) watch.Dispose();
            if (demo != null) demo.Dispose();
            Audit.Write("stopped");
        }
        base.Dispose(disposing);
    }
}
