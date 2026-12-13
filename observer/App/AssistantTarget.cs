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
        [DllImport("user32.dll")] private static extern int GetMessageTime();
        private readonly Func<int, Keys, bool> register;
        private readonly Action<int> unregister;
        private readonly Func<IntPtr> foreground;
        private readonly Func<int> milliseconds;
        private readonly IntPtr owner;
        private Action<IntPtr> receive;
        private int armedAt, id;
        private Keys key;
        private IntPtr expected;
        private static int sequence = 0x3751;

        internal WindowPicker(IntPtr owner) : this(
            (number, code) => RegisterHotKey(owner, number, 0x4003, (uint)code),
            number => UnregisterHotKey(owner, number), Desktop.GetForegroundWindow,
            () => Environment.TickCount) { this.owner = owner; }

        internal WindowPicker(Func<int, Keys, bool> register, Action<int> unregister, Func<IntPtr> foreground, Func<int> milliseconds)
        {
            this.register = register; this.unregister = unregister; this.foreground = foreground; this.milliseconds = milliseconds;
        }

        internal bool Arm(Action<IntPtr> callback, IntPtr original = default(IntPtr))
        {
            if (receive != null || sequence >= 0xbfff) return false;
            expected = original;
            key = expected == IntPtr.Zero ? Keys.F8 : Keys.F9;
            id = ++sequence;
            if (!register(id, key)) return false;
            armedAt = milliseconds();
            receive = callback;
            Application.AddMessageFilter(this);
            return true;
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (receive == null || message.HWnd != owner || message.Msg != 0x312 || message.WParam != new IntPtr(id)) return false;
            int payload = message.LParam.ToInt32();
            if ((payload >> 16) != (int)key || (payload & 0xFFFF) != 3) Finish(IntPtr.Zero);
            else Select(GetMessageTime());
            return true;
        }

        internal void Expire() { if (receive != null && unchecked((uint)(milliseconds() - armedAt)) >= 15000) Finish(IntPtr.Zero); }
        internal void Select(int posted)
        {
            if (receive == null) return;
            int now = milliseconds();
            if (unchecked(posted - armedAt) <= 0 || unchecked((uint)(now - posted)) > 150 ||
                unchecked((uint)(now - armedAt)) >= 15000) { Finish(IntPtr.Zero); return; }
            var window = foreground();
            Finish(expected == IntPtr.Zero || expected == window ? window : IntPtr.Zero);
        }

        private void Finish(IntPtr window)
        {
            var callback = receive;
            if (callback == null) return;
            Dispose();
            callback(window);
        }

        public void Dispose()
        {
            if (receive == null) return;
            receive = null;
            Application.RemoveMessageFilter(this);
            unregister(id);
        }
    }

    internal sealed class WindowCandidate : IDisposable
    {
        private delegate void WindowEvent(IntPtr hook, uint code, IntPtr window, int obj, int child, uint thread, uint time);
        [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
            WindowEvent callback, int pid, int thread, uint flags);
        [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
        private readonly WindowEvent callback;
        private readonly Func<IntPtr> foreground;
        private readonly IntPtr selected;
        private IntPtr hook;
        private bool consumed;
        private volatile bool lost;
        private Selection confirmed;

        internal WindowCandidate(IntPtr window, Func<IntPtr> foreground)
        {
            this.foreground = foreground; selected = window;
        }

        internal WindowCandidate(IntPtr window) : this(window, Desktop.GetForegroundWindow)
        {
            callback = delegate(IntPtr unused, uint code, IntPtr current, int obj, int child, uint thread, uint time) { Changed(current); };
            hook = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
            if (hook == IntPtr.Zero) lost = true;
        }

        private void Reject()
        {
            lost = true;
            if (confirmed != null) confirmed.Revoke();
        }

        internal void Changed(IntPtr window) { if (window != selected) Reject(); }
        internal bool Valid
        {
            get
            {
                if (!lost && (selected == IntPtr.Zero || foreground() != selected)) Reject();
                return !lost;
            }
        }

        internal Selection Confirm(IntPtr window, Func<IntPtr, Selection> capture)
        {
            if (consumed || window != selected || !Valid) { Reject(); return null; }
            consumed = true;
            confirmed = capture(selected);
            if (confirmed != null && Valid && confirmed.Valid) return confirmed;
            Reject();
            return null;
        }

        public void Dispose()
        {
            Reject();
            if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
            if (confirmed != null) { confirmed.Dispose(); confirmed = null; }
            GC.KeepAlive(callback);
        }
    }

    internal sealed class Selection : IDisposable
    {
        private readonly Func<IntPtr> foreground;
        private readonly Func<bool> same;
        private readonly WindowLifetime lifetime;
        private readonly IntPtr selected;
        private readonly System.Threading.CancellationTokenSource lostToken = new System.Threading.CancellationTokenSource();
        private static long generation;
        internal WindowProof Proof { get; private set; }
        private volatile bool lost;

        internal Selection(IntPtr window, Func<IntPtr> foreground, Func<bool> same)
        {
            selected = window; this.foreground = foreground; this.same = same;
        }

        private Selection(Target target)
        {
            selected = target.Handle;
            foreground = Desktop.GetForegroundWindow;
            lifetime = new WindowLifetime(target);
            same = () => lifetime.Active && WindowLifetime.SameProcess(target);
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

        internal void Revoke()
        {
            if (lost) return;
            lost = true;
            try { lostToken.Cancel(); }
            catch (AggregateException) { Audit.Write("selection_cancel_failed"); }
        }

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
            if (lifetime != null) lifetime.Dispose();
        }
    }
}
