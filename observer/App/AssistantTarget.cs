using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal static class AssistantTarget
    {
        internal static bool Valid(DesktopScope scope, ObservedChat frame)
        {
            return Valid(scope, frame, Desktop.GetForegroundWindow);
        }

        internal static bool Valid(DesktopScope scope, ObservedChat frame, Func<IntPtr> foreground)
        {
            if (scope == null || scope.Group || scope.Synthetic || scope.Stop.IsCancellationRequested ||
                scope.Contact != "文件传输助手" || frame == null || frame.Identity == null ||
                frame.Identity.Plugin != "weixin" || frame.Window == IntPtr.Zero || frame.Window != scope.AuthorizedWindow || frame.View == null ||
                frame.View.Title != scope.Contact || foreground() != frame.Window) return false;
            return frame.Identity.Valid(scope) && foreground() == frame.Window;
        }
    }

    internal sealed class WindowPicker : IMessageFilter, IDisposable
    {
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr owner, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr owner, int id);
        private readonly Func<bool> register;
        private readonly Action unregister;
        private readonly Func<IntPtr> foreground;
        private readonly Func<long> milliseconds;
        private Action<IntPtr> receive;
        private long deadline;
        private const int SelectId = 0x3752;

        internal WindowPicker(IntPtr owner) : this(
            () => RegisterHotKey(owner, SelectId, 0x4003, (uint)Keys.F8),
            () => UnregisterHotKey(owner, SelectId), Desktop.GetForegroundWindow,
            () => (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency)) { }

        internal WindowPicker(Func<bool> register, Action unregister, Func<IntPtr> foreground, Func<long> milliseconds)
        {
            this.register = register; this.unregister = unregister; this.foreground = foreground; this.milliseconds = milliseconds;
        }

        internal bool Arm(Action<IntPtr> callback)
        {
            if (receive != null || !register()) return false;
            deadline = milliseconds() + 15000;
            receive = callback;
            Application.AddMessageFilter(this);
            return true;
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (receive == null || message.Msg != 0x312 || message.WParam.ToInt32() != SelectId) return false;
            Select();
            return true;
        }

        internal void Expire() { if (receive != null && milliseconds() >= deadline) Select(); }
        internal void Select()
        {
            var callback = receive;
            if (callback == null) return;
            var window = milliseconds() < deadline ? foreground() : IntPtr.Zero;
            Dispose();
            callback(window);
        }

        public void Dispose()
        {
            if (receive == null) return;
            receive = null;
            Application.RemoveMessageFilter(this);
            unregister();
        }
    }

    internal sealed class Selection : IDisposable
    {
        private delegate void WindowEvent(IntPtr hook, uint code, IntPtr window, int obj, int child, uint thread, uint time);
        [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
            WindowEvent callback, int pid, int thread, uint flags);
        [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
        private readonly WindowEvent callback;
        private readonly Func<IntPtr> foreground;
        private readonly Func<bool> same;
        private readonly WindowLifetime lifetime;
        private readonly IntPtr selected;
        private readonly System.Threading.CancellationTokenSource lostToken = new System.Threading.CancellationTokenSource();
        private static long generation;
        internal WindowProof Proof { get; private set; }
        private IntPtr hook;
        private volatile bool lost;

        internal Selection(IntPtr window, Func<IntPtr> foreground, Func<bool> same)
        {
            selected = window; this.foreground = foreground; this.same = same;
        }

        private Selection(Target target)
        {
            selected = target.Handle;
            foreground = Desktop.GetForegroundWindow;
            callback = delegate(IntPtr unused, uint code, IntPtr window, int obj, int child, uint thread, uint time) { Changed(window); };
            hook = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
            lifetime = new WindowLifetime(target);
            same = () => hook != IntPtr.Zero && lifetime.Active && WindowLifetime.SameProcess(target);
            Proof = new WindowProof(selected, target.Pid, target.ThreadId, target.ProcessStart,
                System.Threading.Interlocked.Increment(ref generation), lostToken.Token, () => Valid);
        }

        internal static Selection Capture(IntPtr selected)
        {
            if (selected == IntPtr.Zero || Desktop.GetForegroundWindow() != selected) return null;
            int pid;
            int thread = Desktop.GetWindowThreadProcessId(selected, out pid);
            if (thread == 0 || Desktop.GetForegroundWindow() != selected) return null;
            using (var process = Process.GetProcessById(pid))
            {
                if (process.ProcessName != "Weixin" || process.MainModule.FileVersionInfo.FileVersion != "4.2.1.11" ||
                    Desktop.GetForegroundWindow() != selected) return null;
                var target = new Target(selected, pid, Kind.Unknown, null, process.StartTime.ToUniversalTime().Ticks, thread);
                var selection = new Selection(target);
                if (selection.Valid) return selection;
                selection.Dispose(); return null;
            }
        }

        private void Revoke()
        {
            if (lost) return;
            lost = true;
            try { lostToken.Cancel(); }
            catch (AggregateException) { Audit.Write("selection_cancel_failed"); }
        }

        internal void Changed(IntPtr window) { if (window != selected) Revoke(); }
        internal bool Valid
        {
            get
            {
                if (!lost && (foreground() != selected || !same() || foreground() != selected)) Revoke();
                return !lost;
            }
        }

        public void Dispose()
        {
            Revoke(); lostToken.Dispose();
            if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
            if (lifetime != null) lifetime.Dispose();
            GC.KeepAlive(callback);
        }
    }
}
