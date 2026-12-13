using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;

internal sealed class PairCheck
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Watch source;
    private Snapshot previous;
    private readonly Timeline sample = Timeline.ForControlledSample();
    private int interruptions;
    private int matched;
    private int stableScans;
    private int lastScan;
    private bool done;

    internal bool Finished { get { return done || clock.Elapsed >= TimeSpan.FromMinutes(5); } }

    internal void Check(Watch watch, Rectangle slot)
    {
        var frame = watch.Preview;
        if (frame == null || watch.PanelArea != slot) return;
        if (source != watch || interruptions != watch.Interruptions)
        {
            source = watch;
            interruptions = watch.Interruptions;
            sample.Reset();
            sample.Accept(sample.Generation, frame);
            previous = frame;
            matched = stableScans = 0;
            watch.TestStatus = "可以发送 · 等待第 1 条";
            Audit.Write("pair ready aligned=True right=" + (slot.Left > Desktop.Bounds(watch.Target.Handle).Right));
            return;
        }
        if (frame != previous)
        {
            previous = frame;
            sample.Accept(sample.Generation, frame);
            int added = sample.Added;
            var tail = frame.Rows.Skip(frame.Rows.Length - added);
            bool valid = tail.All(row => row.Own && row.Text == "实时测试456");
            Audit.Write("pair update added=" + added + " valid=" + valid);
            if (added > 0 && (!valid || matched + added > 2))
            {
                Audit.Write("pair unexpected increment");
                done = true;
                return;
            }
            matched += added;
            if (matched == 1) watch.TestStatus = "已识别 1 条 · 请再发 1 条";
            if (matched == 2) watch.TestStatus = "已识别 2 条 · 正在复核";
        }
        if (matched == 2 && watch.Scans != lastScan)
        {
            lastScan = watch.Scans;
            if (++stableScans >= 10)
            {
                Audit.Write("pair verified=2 stableScans=" + stableScans);
                done = true;
            }
        }
    }
}
