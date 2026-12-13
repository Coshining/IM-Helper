using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal sealed class WindowLifetime : IDisposable
{
    private delegate void WinEvent(IntPtr hook, uint code, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback,
        int pid, int thread, uint flags);
    [DllImport("user32")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    private readonly Target target;
    private readonly Action lost;
    private readonly WinEvent callback;
    private IntPtr registration;
    private volatile bool retired;

    internal WindowLifetime(Target target, Action lost = null)
    {
        this.target = target;
        this.lost = lost;
        if (target.ProcessStart == 0 || target.ThreadId == 0) return;
        callback = OnWindowEvent;
        registration = SetWinEventHook(0x8000, 0x8001, IntPtr.Zero, callback, target.Pid, target.ThreadId, 0);
    }

    private void OnWindowEvent(IntPtr hook, uint code, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        if (retired || window != target.Handle || objectId != 0 || childId != 0) return;
        retired = true;
        if (lost != null) lost();
    }

    internal static bool SameProcess(Target target)
    {
        int pid;
        if (Desktop.GetWindowThreadProcessId(target.Handle, out pid) != target.ThreadId || pid != target.Pid)
            return false;
        try
        {
            using (var process = Process.GetProcessById(pid))
                return process.StartTime.ToUniversalTime().Ticks == target.ProcessStart;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    internal bool Active { get { return registration != IntPtr.Zero && !retired; } }

    public void Dispose()
    {
        retired = true;
        if (registration != IntPtr.Zero) UnhookWinEvent(registration);
        registration = IntPtr.Zero;
        GC.KeepAlive(callback);
    }
}
