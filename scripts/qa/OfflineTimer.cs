using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class OfflineTimer : IDisposable
{
    internal int Interval { get; set; }
    internal event EventHandler Tick { add { } remove { } }
    internal void Start() { }
    internal void Stop() { }
    public void Dispose() { }
}

#if LIFETIME
internal sealed class SyntheticProcess : IDisposable
{
    internal DateTime StartTime { get; private set; }
    internal static SyntheticProcess From(int pid)
    {
        return new SyntheticProcess { StartTime = new DateTime(pid + 1000, DateTimeKind.Utc) };
    }
    public void Dispose() { }
}

internal sealed partial class WindowLifetime
{
    private static readonly Dictionary<IntPtr, Action> Listeners = new Dictionary<IntPtr, Action>();
    private static int sequence;
    internal static int DestroyCount { get; private set; }
    private IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent handler, int pid, int thread, uint flags)
    {
        var key = new IntPtr(++sequence);
        var original = Desktop.Layers.Single(layer => layer.Target.Handle == target.Handle);
        Listeners.Add(key, delegate {
            if (Desktop.Layers.Contains(original) || first > 0x8001 || last < 0x8001) return;
            DestroyCount++;
            handler(key, 0x8001, original.Target.Handle, 0, 0, (uint)thread, 0);
        });
        return key;
    }
    internal static void Deliver()
    {
        foreach (var notify in Listeners.Values.ToArray()) notify();
    }
    private static bool UnhookWinEvent(IntPtr handle) { return Listeners.Remove(handle); }
}
#endif
