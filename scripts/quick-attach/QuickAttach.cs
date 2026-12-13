using System;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

internal static class QuickAttach
{
    private static readonly ConditionalWeakTable<Form, AttachButton> Buttons = new ConditionalWeakTable<Form, AttachButton>();
    internal static event Action<Form> Detached;

    internal static Button Create(Form owner, Action<string> onIncoming, Action<string> onStatus)
    {
        if (owner == null || owner.IsDisposed) throw new ArgumentException("侧栏不可用", "owner");
        return Buttons.GetValue(owner, form => new AttachButton(form, onStatus));
    }

    internal static IntPtr Selected(Form owner)
    {
        AttachButton button;
        return owner != null && Buttons.TryGetValue(owner, out button) ? button.Current() : IntPtr.Zero;
    }

    internal static void Detach(Form owner)
    {
        AttachButton button;
        if (owner != null && Buttons.TryGetValue(owner, out button)) button.Stop(null);
    }

    private static void NotifyDetached(Form owner)
    {
        var notify = Detached;
        if (notify != null) notify(owner);
#if QUICK_VISION
        global::QuickVision.Stop(owner);
#endif
    }

    private sealed class Target : IDisposable
    {
        internal readonly IntPtr Window;
        private readonly uint pid, thread;
        private readonly SafeProcessHandle process;

        private Target(IntPtr window, uint processId, uint threadId, SafeProcessHandle handle)
        {
            Window = window; pid = processId; thread = threadId; process = handle;
        }

        internal static Target Pick(Point point)
        {
            IntPtr window = GetAncestor(WindowFromPoint(point), 2);
            if (window == IntPtr.Zero) return null;
            uint pid;
            uint thread = GetWindowThreadProcessId(window, out pid);
            if (thread == 0 || pid == 0) return null;
            const uint Synchronize = 0x00100000, QueryLimitedInformation = 0x1000;
            var handle = OpenProcess(Synchronize | QueryLimitedInformation, false, pid);
            try
            {
                var path = new StringBuilder(1024);
                int length = path.Capacity;
                if (handle.IsInvalid || !QueryFullProcessImageName(handle, 0, path, ref length) ||
                    !String.Equals(Path.GetFileName(path.ToString()), "Weixin.exe", StringComparison.OrdinalIgnoreCase))
                    return null;
                var target = new Target(window, pid, thread, handle);
                if (!target.Valid()) return null;
                handle = null;
                return target;
            }
            finally { if (handle != null) handle.Dispose(); }
        }

        internal bool Valid()
        {
            uint currentPid;
            return IsWindowVisible(Window) && !IsIconic(Window) && GetAncestor(Window, 2) == Window &&
                GetWindowThreadProcessId(Window, out currentPid) == thread && currentPid == pid &&
                WaitForSingleObject(process, 0) == 0x102;
        }

        public void Dispose() { process.Dispose(); }
    }

    private sealed class AttachButton : Button
    {
        private readonly Form owner;
        private readonly Action<string> report;
        private readonly Timer timer = new Timer { Interval = 120 };
        private readonly object gate = new object();
        private Target target;
        private IntPtr sidebar;
        private int started;
        private bool picking, firstRelease, pressed, disposed, attached;

        internal AttachButton(Form owner, Action<string> status)
        {
            this.owner = owner;
            report = status ?? delegate { };
            Text = "贴到微信";
            AutoSize = true;
            timer.Tick += Tick;
            owner.HandleDestroyed += OwnerLost;
            owner.VisibleChanged += OwnerChanged;
            owner.Resize += OwnerChanged;
            owner.Disposed += OwnerDisposed;
        }

        internal IntPtr Current(bool requireAttached = true)
        {
            lock (gate)
            {
                if (target == null || (requireAttached && !attached)) return IntPtr.Zero;
                if (IsWindowVisible(sidebar) && !IsIconic(sidebar) && target.Valid()) return target.Window;
                target.Dispose();
                target = null;
                return IntPtr.Zero;
            }
        }

        private void BeginPick(bool mouseDown)
        {
            if (disposed || !owner.IsHandleCreated || !owner.Visible || owner.WindowState == FormWindowState.Minimized) return;
            firstRelease = pressed = mouseDown;
            picking = true;
            started = Environment.TickCount;
            Cursor = Cursors.Cross;
            Capture = true;
            if (!Capture) { Stop("无法开始选窗，请重试。"); return; }
            System.Windows.Forms.Cursor.Current = Cursors.Cross;
            timer.Start();
            report("将准星拖到已打开的微信聊天窗口松开，或点击该窗口。仅跟随位置，不读取聊天。再次点按钮取消。");
        }

        private void FinishPick(Point point)
        {
            picking = false;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            if (disposed || !timer.Enabled || !owner.IsHandleCreated || !owner.Visible ||
                owner.WindowState == FormWindowState.Minimized) { Stop(null); return; }
            var chosen = Target.Pick(point);
            if (chosen == null) { Stop("未选中可用的微信窗口，请重新选择。"); return; }
            lock (gate) { sidebar = owner.Handle; target = chosen; }
            if (!Follow()) { Stop("窗口已失效或无法贴靠。"); return; }
            lock (gate)
            {
                if (target != chosen) return;
                attached = true;
            }
            Text = "取消跟随";
            report("正在跟随所选微信窗口，仅同步位置。");
        }

        protected override void OnClick(EventArgs args)
        {
            if (timer.Enabled) Stop("已取消跟随。");
            else BeginPick(false);
            base.OnClick(args);
        }

        protected override void WndProc(ref Message message)
        {
            const int LeftDown = 0x201, LeftUp = 0x202, DoubleClick = 0x203, RightDown = 0x204;
            if (message.Msg == LeftDown || message.Msg == DoubleClick)
            {
                if (picking) pressed = true;
                else if (timer.Enabled) Stop("已取消跟随。");
                else BeginPick(true);
                return;
            }
            if (picking && message.Msg == RightDown) { Stop("已取消选窗。"); return; }
            if (message.Msg == LeftUp)
            {
                if (!picking || !pressed || !Capture) return;
                pressed = false;
                int coordinates = unchecked((int)message.LParam.ToInt64());
                Point point = new Point(unchecked((short)coordinates), coordinates >> 16);
                if (!ClientRectangle.Contains(point)) FinishPick(PointToScreen(point));
                else if (firstRelease) firstRelease = false;
                else Stop("已取消选窗。");
                return;
            }
            base.WndProc(ref message);
        }

        protected override void OnMouseCaptureChanged(EventArgs args)
        {
            base.OnMouseCaptureChanged(args);
            if (picking && !Capture) Stop("已取消选窗。");
        }

        private void Tick(object sender, EventArgs args)
        {
            if (picking)
            {
                if (!Capture || unchecked(Environment.TickCount - started) >= 15000) Stop("选窗已结束，请重新选择。");
                return;
            }
            if (!Follow()) Stop("窗口已关闭、最小化或失效，已停止跟随。");
        }

        private bool Follow()
        {
            IntPtr window = Current(false);
            BoundsRect chat, panel;
            if (window == IntPtr.Zero || !GetWindowRect(window, out chat) || !GetWindowRect(sidebar, out panel) ||
                chat.Right <= chat.Left || chat.Bottom <= chat.Top) return false;
            Rectangle work = Screen.FromHandle(window).WorkingArea;
            int width = panel.Right - panel.Left, height = panel.Bottom - panel.Top;
            int gap = 6;
            try { gap = Math.Max(1, (int)GetDpiForWindow(sidebar) / 16); }
            catch (EntryPointNotFoundException) { }
            int right = chat.Right + gap, left = chat.Left - gap - width;
            int desired = right + width <= work.Right ? right : left >= work.Left ? left :
                work.Right - chat.Right >= chat.Left - work.Left ? work.Right - width : work.Left;
            int horizontal = Math.Max(work.Left, Math.Min(desired, work.Right - width));
            int vertical = Math.Max(work.Top, Math.Min(chat.Top, work.Bottom - height));
            if (horizontal == panel.Left && vertical == panel.Top) return true;
            const uint NoSize = 1, NoZOrder = 4, NoActivate = 16, NoOwnerZOrder = 512;
            return Current(false) == window && SetWindowPos(sidebar, IntPtr.Zero, horizontal, vertical, 0, 0,
                NoSize | NoZOrder | NoActivate | NoOwnerZOrder);
        }

        internal void Stop(string reason)
        {
            bool wasAttached;
            timer.Stop();
            lock (gate)
            {
                wasAttached = attached;
                if (target != null) target.Dispose();
                target = null;
                attached = false;
                sidebar = IntPtr.Zero;
            }
            bool release = picking;
            picking = pressed = firstRelease = false;
            if (release && Capture) Capture = false;
            if (wasAttached) NotifyDetached(owner);
            if (disposed) return;
            Cursor = Cursors.Default;
            Text = "贴到微信";
            if (reason != null) report(reason);
        }

        private void OwnerLost(object sender, EventArgs args) { Stop(null); }
        private void OwnerDisposed(object sender, EventArgs args) { Dispose(); }
        private void OwnerChanged(object sender, EventArgs args)
        {
            if (timer.Enabled && (!owner.Visible || owner.WindowState == FormWindowState.Minimized)) Stop(null);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                owner.HandleDestroyed -= OwnerLost;
                owner.VisibleChanged -= OwnerChanged;
                owner.Resize -= OwnerChanged;
                owner.Disposed -= OwnerDisposed;
                Buttons.Remove(owner);
                Stop(null);
                timer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BoundsRect { internal int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out BoundsRect bounds);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int horizontal,
        int vertical, int width, int height, uint flags);
    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeProcessHandle process, uint timeout);
}
