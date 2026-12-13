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
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 120 };
    private readonly EventWaitHandle stop;
    private readonly IWindowSource source;
    private readonly bool assistantOnly;
    private readonly PairCheck pair;
    private readonly Demo demo;
    private DateTime refresh;
    private volatile bool locked;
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
            var old = entry.Value.Target;
            if (targets.TryGetValue(entry.Key, out current) && current.Pid == old.Pid &&
                old.Kind == current.Kind && old.Caption == current.Caption) continue;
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

    private void Tick(object sender, EventArgs args)
    {
        if (stop.WaitOne(0) || (demo != null && demo.IsDisposed) || (pair != null && pair.Finished))
        {
            timer.Stop(); ExitThread(); return;
        }
        if (locked)
        {
            foreach (var watch in watches.Values) watch.Interrupt();
            return;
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
            if (!area.IsEmpty && (demo != null || watches.ContainsKey(foreground)))
            {
                panel = Sidebar.Place(area, Screen.FromRectangle(area).WorkingArea, Desktop.GetDpiForWindow(entry.Key));
                if (areas.Values.Concat(slots).Any(rect => rect.IntersectsWith(panel))) panel = Rectangle.Empty;
                if (!panel.IsEmpty) slots.Add(panel);
            }
            var watch = entry.Value;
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
            foreach (var watch in watches.Values) watch.Dispose();
            if (demo != null) demo.Dispose();
            Audit.Write("stopped");
        }
        base.Dispose(disposing);
    }
}
