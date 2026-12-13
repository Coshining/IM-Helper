using System;
using System.Drawing;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Win32;

internal sealed partial class ActionChecks : IDisposable
{
    private static readonly FieldInfo Pending = typeof(Watch).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly Rectangle Slot = new Rectangle(908, 50, 360, 640);
    private static int passed;
    private static int failed;
    internal static Action OnCapture = delegate { };
    private readonly Surface main = new Surface(1, Kind.Main, "Weixin", new Rectangle(300, 50, 600, 640), 1);
    private readonly Watch watch;
    private readonly int generation;
    private readonly Snapshot preview;

    private ActionChecks(bool bound = false)
    {
        Desktop.Layers.Clear();
        Desktop.Layers.Add(main);
        Desktop.Foreground = main.Target.Handle;
#if BINDING
        watch = new Watch(main.Target, false, bound ? proof : null);
#else
        watch = new Watch(main.Target, false);
#endif
        Tick();
        Tick();
        generation = watch.Generation;
        preview = watch.Preview;
        if (preview == null) throw new InvalidOperationException("prime");
#if BINDING
        if (bound) proof.Bind(main, generation, preview);
#endif
    }

    private void Tick(bool wait = true)
    {
        ReplayClock.UtcNow = ReplayClock.UtcNow.AddMilliseconds(480);
        watch.Tick(main.Area, Slot, null);
        var pending = (Task)Pending.GetValue(watch);
        if (wait && pending != null && !pending.Wait(3000)) throw new TimeoutException();
    }

    private static void Check(string id, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine("{0} {1} {2}", ok ? "PASS" : "FAIL", id, detail);
    }

    private static void Attempt(string id, Action<ActionChecks> change, bool allow = false)
    {
        using (var test = new ActionChecks())
        {
            change(test);
            var current = Desktop.Layers.Find(layer => layer.Target.Handle == test.main.Target.Handle);
            int reads = current.Reads;
            bool result = test.watch.Revalidate(test.generation, test.preview);
            int extra = current.Reads - reads;
            Check("Action." + id, result == allow && (!allow || extra == 1),
                "expected=" + allow + " accepted=" + result + " targetReads=" + extra);
        }
    }

    private static void LockCycle()
    {
        SystemEvents.Change(SessionSwitchReason.SessionLock);
        SystemEvents.Change(SessionSwitchReason.SessionUnlock);
    }

    private static void Conditions()
    {
        Attempt("stable", test => { }, true);
        using (var test = new ActionChecks())
        {
            test.main.Frame = 2;
            ReplayClock.UtcNow = ReplayClock.UtcNow.AddMilliseconds(120);
            test.watch.Tick(test.main.Area, Slot, null);
            Check("Action.frontSwitch", test.watch.Preview == null, "elapsed=120 oldShown=" + (test.watch.Preview == test.preview));
        }
        using (var test = new ActionChecks())
        {
            bool stale = test.watch.Revalidate(test.generation - 1, test.preview);
            bool clone = test.watch.Revalidate(test.generation, new Snapshot(test.preview.Title, test.preview.Rows));
            Check("Action.stale", !stale && !clone && test.main.Reads == 2, "generation=" + stale + " clone=" + clone);
        }
        Attempt("changed", test => test.main.Frame = 2);
        Attempt("focus", test => Desktop.Foreground = IntPtr.Zero);
        Attempt("dpi", test => test.main.Dpi = 144);
        Attempt("move", test => test.main.Area.Offset(1, 0));
        Attempt("lock", test => LockCycle());
        Attempt("cover", test => Desktop.Layers.Insert(0, new Surface(5, Kind.Unknown, "cover", test.main.Area, 0)));
        Attempt("focusDuring", test => OnCapture = () => Desktop.Foreground = IntPtr.Zero);
        Attempt("lockDuring", test => OnCapture = LockCycle);
        Attempt("disposed", test => test.watch.Dispose());
        Attempt("reusedIdentity", test => Desktop.Layers[0] = new Surface(1, Kind.Main, "Weixin", test.main.Area, 1));
#if LIFETIME
        Attempt("destroyDelivered", test => {
            Desktop.Layers[0] = new Surface(1, Kind.Main, "Weixin", test.main.Area, 1);
            WindowLifetime.Deliver();
        });
#endif
    }

    private void Late(bool lockCycle)
    {
        main.Frame = 2;
        Tick();
        var previous = (Task<Snapshot>)Pending.GetValue(watch);
        var held = new TaskCompletionSource<Snapshot>();
        Pending.SetValue(watch, held.Task);
        string name = lockCycle ? "Late.lock" : "Late.switch";
        try
        {
            if (lockCycle) LockCycle(); else main.Frame = 3;
            Tick(false);
            bool blocked = !watch.Revalidate(generation, preview) && watch.Preview == null;
            Check(name + "Pending", blocked, "blocked=" + blocked);
        }
        finally { held.SetResult(previous.Result); }
        main.Frame = 2;
        Tick();
        Check(name + "Discard", watch.Preview == null && Pending.GetValue(watch) != null,
            "oldShown=" + (watch.Preview == previous.Result));
        Tick();
        bool fresh = watch.Preview == Recognizer.Frames[2] && watch.Revalidate(watch.Generation, watch.Preview);
        Check(name + "Fresh", fresh && !watch.Revalidate(generation, preview), "fresh=" + fresh);
    }

    private void InterruptPending()
    {
        main.Frame = 2;
        Tick();
        var previous = (Task<Snapshot>)Pending.GetValue(watch);
        var held = new TaskCompletionSource<Snapshot>();
        Pending.SetValue(watch, held.Task);
        try
        {
            main.Frame = 3;
            Tick(false);
            watch.Interrupt();
        }
        finally { held.SetResult(previous.Result); }
        main.Frame = 4;
        Tick();
        Tick();
        Check("Late.interrupt", watch.Generation > generation && watch.Added == 0 && watch.Preview == Recognizer.Frames[4],
            "generationDelta=" + (watch.Generation - generation) + " added=" + watch.Added);
    }

    [STAThread]
    private static int Main()
    {
        try
        {
            Recognizer.Frames.Add(1, ReadOnlyChecks.View("A", "x"));
            Recognizer.Frames.Add(2, ReadOnlyChecks.View("B", "y"));
            Recognizer.Frames.Add(3, ReadOnlyChecks.View("C", "z"));
            Recognizer.Frames.Add(4, ReadOnlyChecks.View("A", "x", "x"));
            Conditions();
            using (var test = new ActionChecks()) test.Late(false);
            using (var test = new ActionChecks()) test.Late(true);
            using (var test = new ActionChecks()) test.InterruptPending();
            Console.WriteLine("actions pass={0} fail={1}", passed, failed);
#if BINDING
            RunBinding();
#endif
#if EDGE
            if (!HostChecks.Run()) return 2;
#endif
            return failed == 0 ? 0 : 2;
        }
        catch (Exception error)
        {
            Console.WriteLine("action_error type=" + error.GetType().Name + " at=" + error.StackTrace);
            return 1;
        }
    }

    public void Dispose()
    {
        OnCapture = delegate { };
        watch.Dispose();
    }
}
