#if OBSERVATION_REPLAY
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Win32;

internal sealed class WindowLifetime : IDisposable
{
    private readonly Target target;
    internal WindowLifetime(Target target) { this.target = target; }
    internal static bool SameProcess(Target current) { return Desktop.Layers.Any(layer => layer.Target == current); }
    internal bool Active { get { return SameProcess(target); } }
    public void Dispose() { }
}

internal static class ObservationReplay
{
    private static readonly FieldInfo Pending = typeof(Watch).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic);
    private static void Require(bool condition, string label)
    {
        Console.WriteLine((condition ? "PASS " : "FAIL ") + label);
        if (!condition) throw new InvalidOperationException(label);
    }

    private static void Tick(Watch watch, Surface surface)
    {
        ReplayClock.UtcNow = ReplayClock.UtcNow.AddMilliseconds(480);
        watch.Tick(surface.Area, new Rectangle(610, 0, 360, 640), null);
    }

    private static void Finish(Watch watch, Surface surface)
    {
        var task = (Task)Pending.GetValue(watch);
        if (task == null || !task.Wait(3000)) throw new TimeoutException();
        Tick(watch, surface);
    }

    [STAThread]
    private static int Main()
    {
        var surface = new Surface(1, Kind.Main, "Weixin", new Rectangle(0, 0, 600, 640), 1);
        Desktop.Layers.Add(surface);
        Desktop.Foreground = surface.Target.Handle;
        Recognizer.Frames[1] = ReadOnlyChecks.View("A", "x");
        Recognizer.Frames[2] = ReadOnlyChecks.View("A", "x", "x");
        Recognizer.Frames[3] = ReadOnlyChecks.View("B", "y");
        using (var watch = new Watch(surface.Target, false))
        {
            Tick(watch, surface);
            Finish(watch, surface);
            var old = watch.Preview;
            int generation = watch.Generation;
            Require(watch.Revalidate(generation, old) && surface.Reads == 3, "action.freshCapture");
            Require(!watch.Revalidate(generation + 1, old), "action.staleGeneration");
            surface.Frame = 2;
            Tick(watch, surface);
            Finish(watch, surface);
            Require(!watch.Revalidate(generation, old) && watch.Preview != null, "action.oldSnapshot");
            surface.Frame = 3;
            Require(!watch.Revalidate(generation, watch.Preview) && watch.Preview == null, "action.betweenTicks");
            Tick(watch, surface);
            Finish(watch, surface);
            var beforeLock = watch.Preview;
            SystemEvents.Change(SessionSwitchReason.SessionLock);
            SystemEvents.Change(SessionSwitchReason.SessionUnlock);
            Require(beforeLock != null && !watch.Revalidate(watch.Generation, beforeLock), "action.lockBetweenTicks");
            Tick(watch, surface);
            Finish(watch, surface);
            var pending = new TaskCompletionSource<Snapshot>();
            Pending.SetValue(watch, pending.Task);
            surface.Frame = 1;
            Tick(watch, surface);
            surface.Frame = 3;
            pending.SetResult(Recognizer.Frames[3]);
            Tick(watch, surface);
            Require(watch.Preview == null, "action.rejectLateABA");
            Finish(watch, surface);
            Require(watch.Preview == Recognizer.Frames[3], "action.freshAfterABA");
            surface.Frame = 1;
            ReplayClock.UtcNow = ReplayClock.UtcNow.AddMilliseconds(120);
            watch.Tick(surface.Area, new Rectangle(610, 0, 360, 640), null);
            Require(watch.Preview == null, "switch.mainBeforePoll");
            Finish(watch, surface);
            Require(watch.Preview == Recognizer.Frames[1] && watch.Added == 0, "switch.mainRebound");
            int beforePause = watch.Generation;
            pending = new TaskCompletionSource<Snapshot>();
            Pending.SetValue(watch, pending.Task);
            surface.Frame = 2;
            Tick(watch, surface);
            watch.Interrupt();
            pending.SetResult(Recognizer.Frames[1]);
            Tick(watch, surface);
            Finish(watch, surface);
            Require(watch.Generation > beforePause && watch.Preview == Recognizer.Frames[2] && watch.Added == 0,
                "action.interruptSupersededTask");
            var replaced = new Surface(1, Kind.Main, "Weixin", surface.Area, 3);
            Desktop.Layers[0] = replaced;
            Require(!watch.CanReuse(replaced.Target) && watch.Preview == null, "window.recycledRejected");
            using (var next = new Watch(replaced.Target, false))
            {
                Tick(next, replaced);
                Finish(next, replaced);
                Require(next.Preview != null && next.Added == 0, "window.recycledBaseline");
            }
        }
        return 0;
    }
}
#endif
