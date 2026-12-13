#if OBSERVATION_REPLAY
using System;
using System.Drawing;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Win32;

internal static class ObservationReplay
{
    internal static Action OnResolve = WindowLifetime.Deliver;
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

    private static void FocusRoundTrip(Surface main)
    {
        var other = new Surface(2, Kind.Chat, "A", new Rectangle(1100, 0, 600, 640), 1);
        Desktop.Layers.Add(other);
        using (var watch = new Watch(main.Target, false))
        {
            Tick(watch, main);
            Finish(watch, main);
            var previous = watch.Preview;
            int generation = watch.Generation;
            Desktop.Foreground = other.Target.Handle;
            Tick(watch, main);
            Desktop.Foreground = main.Target.Handle;
            Tick(watch, main);
            Require(previous != null && !watch.Revalidate(generation, previous) && watch.Generation > generation,
                "focus.rejectUnattendedRoundTrip");
            if (watch.Preview == null) Finish(watch, main);
            Require(watch.Preview != null && watch.Added == 0, "focus.restoreBaseline");
        }
        Desktop.Layers.Remove(other);
    }

    [STAThread]
    private static int Main()
    {
        const string qt = "Qt51514QWindowIcon";
        Require(Weixin.Classify(qt, "普通窗口") == Kind.Unknown && Weixin.Classify(qt, "文件传输助手") == Kind.Unknown &&
            Weixin.Classify(qt, "微信") == Kind.Unknown, "role.noCaptionTrust");
        Require(Weixin.Classify(qt, "甲", true, false) == Kind.Unknown &&
            Weixin.Classify(qt, "甲", false, true) == Kind.Unknown, "role.incomplete");
        Require(Weixin.Classify("mmui::SNSWindow", "甲", true, true) == Kind.Unknown, "role.conflicting");
        Require(Weixin.Classify(qt, "甲", true, true) == Kind.Chat &&
            Weixin.Classify(qt, "微信", true, true) == Kind.Main, "role.pairedControls");
        Require(Weixin.Classify("mmui::ChatSingleWindow", "甲") == Kind.Chat, "role.explicitChat");
        var surface = new Surface(1, Kind.Main, "Weixin", new Rectangle(0, 0, 600, 640), 1);
        Desktop.Layers.Add(surface);
        Desktop.Foreground = surface.Target.Handle;
        Recognizer.Frames[1] = ReadOnlyChecks.View("A", "x");
        Recognizer.Frames[2] = ReadOnlyChecks.View("A", "x", "x");
        Recognizer.Frames[3] = ReadOnlyChecks.View("B", "y");
        FocusRoundTrip(surface);
        foreach (var kind in new[] { Weixin.Classify("mmui::ChatSingleWindow", "A"), Weixin.Classify(qt, "A", true, true) })
        {
            var chat = new Surface(2, kind, "A", surface.Area, 1);
            Desktop.Layers[0] = chat;
            Desktop.Foreground = chat.Target.Handle;
            using (var independent = new Watch(chat.Target, false))
            {
                Tick(independent, chat);
                Finish(independent, chat);
                Require(independent.Preview != null && independent.Revalidate(independent.Generation, independent.Preview),
                    "role.independentPreview");
            }
        }
        Desktop.Layers[0] = surface;
        Desktop.Foreground = surface.Target.Handle;
        using (var watch = new Watch(surface.Target, false))
        {
            Tick(watch, surface);
            Finish(watch, surface);
            var old = watch.Preview;
            int generation = watch.Generation;
            int resolutions = 0;
            OnResolve = delegate { if (++resolutions == 2) surface.Frame = 2; };
            bool accepted = watch.Revalidate(generation, old);
            OnResolve = delegate { };
            Require(resolutions == 2 && !accepted && watch.Preview == null, "action.finalDispatchChange");
            surface.Frame = 1;
            Tick(watch, surface);
            Finish(watch, surface);
            old = watch.Preview;
            generation = watch.Generation;
            int reads = surface.Reads;
            Require(watch.Revalidate(generation, old) && surface.Reads - reads == 2, "action.freshCapture");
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
            WindowLifetime.Deliver();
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
