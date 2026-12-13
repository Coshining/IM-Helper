using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal static class LiveCheck
{
    internal static void Run(EventWaitHandle stop)
    {
        var target = new Weixin().Discover().Single(item => item.IsAssistant);
        var area = Desktop.Bounds(target.Handle);
        var focus = Desktop.GetForegroundWindow();
        StateChecks.Require(Desktop.Clear(target, area), "test_window_unavailable");
        var clock = Stopwatch.StartNew();
        int scans = 0, observations = 0, attached = 0, duplicates = 0;
        bool stable = true;
        var side = "hidden";
        using (var host = new Host("Assistant", stop))
        using (var timer = new System.Windows.Forms.Timer { Interval = 250 })
        {
            timer.Tick += delegate {
                stable &= focus == Desktop.GetForegroundWindow() && Desktop.Bounds(target.Handle) == area;
                var watch = host.Find(target.Handle);
                if (watch != null && watch.Scans > scans)
                {
                    scans = watch.Scans;
                    var frame = watch.Preview;
                    if (frame != null)
                    {
                        StateChecks.Require(frame.Title == target.Caption && frame.Rows.Length == 2 &&
                            frame.Rows.All(row => row.Own && row.Text == "IM测试123"), "live_pair");
                        observations++;
                        if (watch.Added != 0) duplicates++;
                        var panel = watch.PanelArea;
                        if (!panel.IsEmpty)
                        {
                            var expected = Sidebar.Place(area, Screen.FromRectangle(area).WorkingArea, Desktop.GetDpiForWindow(target.Handle));
                            StateChecks.Require(panel == expected, "live_alignment");
                            side = panel.Left > area.Right ? "right" : "left";
                            attached++;
                        }
                    }
                }
                if (clock.ElapsedMilliseconds >= 15000) stop.Set();
            };
            timer.Start();
            Application.Run(host);
        }
        Audit.Write("live scans=" + scans + " verified=" + observations + " duplicates=" + duplicates +
            " side=" + side + " aligned=" + attached + " focusAndBoundsStable=" + stable +
            " targetForeground=" + (focus == target.Handle));
        StateChecks.Require(observations >= 10 && duplicates == 0 && stable, "live_stability");
    }
}
