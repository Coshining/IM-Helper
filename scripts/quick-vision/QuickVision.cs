using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class QuickVision
{
    private static readonly ConditionalWeakTable<Form, VisionButton> Buttons = new ConditionalWeakTable<Form, VisionButton>();

    internal static Button Create(Form owner, Action<string> incoming, Action<string> status)
    {
        if (owner == null || owner.IsDisposed) throw new ArgumentException("侧栏不可用", "owner");
        if (incoming == null) throw new ArgumentNullException("incoming");
        if (status == null) throw new ArgumentNullException("status");
        return Buttons.GetValue(owner, form => new VisionButton(form, incoming, status));
    }

    internal static void Stop(Form owner)
    {
        VisionButton button;
        if (owner != null && Buttons.TryGetValue(owner, out button)) button.End(null);
    }

    private sealed class VisionButton : Button
    {
        private readonly Form owner;
        private readonly Action<string> incoming, status;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 150 };
        private Session session;
        private RangePicker picker;
        private IntPtr pending;
        private int asked;
        private string last;

        internal VisionButton(Form owner, Action<string> incoming, Action<string> status)
        {
            this.owner = owner; this.incoming = incoming; this.status = status;
            Text = "本机识别"; AutoSize = true;
            timer.Tick += Tick;
            owner.HandleDestroyed += OwnerLost;
            owner.Disposed += OwnerClosed;
            owner.FormClosing += OwnerClosing;
            EnabledChanged += delegate { if (!Enabled) End(null); };
            VisibleChanged += delegate { if (!Visible) End(null); };
            global::QuickAttach.Detached += Detached;
        }

        protected override void OnClick(EventArgs args)
        {
            base.OnClick(args);
            if (IsDisposed || !Enabled || !Visible) return;
            if (session != null || picker != null) { End("已停止本机识别。"); return; }
            IntPtr target = global::QuickAttach.Selected(owner);
            if (target == IntPtr.Zero) { End("请先贴到要观察的微信独立聊天窗。"); return; }
            int elapsed = unchecked(Environment.TickCount - asked);
            if (pending != target || elapsed > 15000)
            {
                pending = target; asked = Environment.TickCount;
                Text = "同意本次";
                status("仅本次观察会本地识别所选独立聊天窗的可见标题和消息区域；不保存、不联网、不证明身份、不发送。再按一次同意并指定消息区域下沿。");
                return;
            }
            pending = IntPtr.Zero;
            if (elapsed < 600) return;
            if (global::QuickAttach.Selected(owner) != target || !WindowReady(target))
            { End("所选窗不是可核验的可见独立聊天窗，未开始识别。"); return; }
            BeginPick(target);
        }

        private void BeginPick(IntPtr target)
        {
            try
            {
                var bounds = Bounds(target);
                int dpi = GetDpiForWindow(target);
                if (bounds.IsEmpty || dpi < 72 || dpi > 384 || !Clear(target, bounds, dpi))
                { End("独立窗须在前台且无遮挡，才能指定消息范围。"); return; }
                picker = new RangePicker(target, bounds, dpi, owner);
                if (!picker.ShowDialog(owner).HasValue)
                { End("已取消消息范围选择。"); return; }
                var range = picker.Selected;
                picker.Dispose(); picker = null;
                if (!range.HasValue || !Clear(target, bounds, dpi) || global::QuickAttach.Selected(owner) != target)
                { End("窗口或边界发生变化，已取消观察。"); return; }
                session = new Session(owner, target, bounds, dpi, range.Value, Caption(target));
                Text = "停止识别";
                timer.Start();
                status("已授权所选消息区域；识别为来信的文字仅显示候选预览，请自行核对收发方向。");
                Observe(session);
            }
            catch (Exception)
            {
                End("无法安全选择可见消息范围，请改用单次读取或手动粘贴。");
            }
        }

        private void Tick(object sender, EventArgs args)
        {
            if (picker != null) return;
            if (session == null) return;
            if (!Enabled || !Visible || !owner.Visible || owner.WindowState == FormWindowState.Minimized ||
                global::QuickAttach.Selected(owner) != session.Window || !WindowReady(session.Window) ||
                Bounds(session.Window) != session.Bounds || Caption(session.Window) != session.Title)
            { End("目标、标题或窗口边界已变化，已停止识别。"); return; }
            if (!Clear(session.Window, session.Bounds, session.Dpi)) session.Interrupt();
        }

        private async void Observe(Session current)
        {
            try
            {
                await Task.Run(() => current.Run((text, valid) => {
                    if (current.Stopped || !valid()) return;
                    try
                    {
                        owner.BeginInvoke(new Action(delegate {
                            if (session != current || !Enabled || !Visible || !valid() || text == last) return;
                            last = text;
                            incoming(text);
                        }));
                    }
                    catch (InvalidOperationException) { current.Interrupt(); }
                }));
            }
            catch (Exception) { current.Reason = "本机 OCR 不可用；可手动粘贴来信。"; }
            if (session == current) End(current.Reason);
        }

        internal void End(string reason)
        {
            if (session != null) session.Interrupt();
            session = null; pending = IntPtr.Zero; last = null;
            timer.Stop();
            if (picker != null) { picker.Cancel(); picker.Dispose(); picker = null; }
            if (IsDisposed || Disposing) return;
            Text = "本机识别";
            if (reason != null && !owner.IsDisposed) status(reason);
        }

        private void Detached(Form form) { if (form == owner) End("已取消贴窗，停止本机识别。"); }
        private void OwnerLost(object sender, EventArgs args) { End(null); }
        private void OwnerClosed(object sender, EventArgs args) { Dispose(); }
        private void OwnerClosing(object sender, FormClosingEventArgs args) { End(null); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                End(null);
                owner.HandleDestroyed -= OwnerLost;
                owner.Disposed -= OwnerClosed;
                owner.FormClosing -= OwnerClosing;
                global::QuickAttach.Detached -= Detached;
                Buttons.Remove(owner);
                timer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class RangePicker : Form
    {
        private readonly IntPtr target;
        private readonly Rectangle original;
        private readonly int dpi;
        private readonly Form owner;
        private readonly string title;
        private bool ready, cancelled;
        private int count;
        internal Rectangle? Selected { get; private set; }

        internal RangePicker(IntPtr target, Rectangle bounds, int dpi, Form owner)
        {
            this.target = target; original = bounds; this.dpi = dpi; this.owner = owner; title = Caption(target);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            Bounds = bounds; TopMost = true; ShowIcon = false;
            BackColor = Color.Lime; TransparencyKey = Color.Lime;
            Opacity = 0.78; KeyPreview = true; Cursor = Cursors.Cross;
            var label = new Label {
                AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
                Text = "已同意本次本地识别。请点击消息区下沿（输入区上方）；Esc 取消。\r\n仅所选区域，不含输入区。",
                BackColor = Color.FromArgb(230, 255, 255, 255), ForeColor = Color.Black,
                Left = Scale(12), Top = Scale(12), Width = Math.Max(240, Width - Scale(24)), Height = Scale(60)
            };
            Controls.Add(label);
            MouseDown += Pick;
            label.MouseDown += Pick;
            KeyDown += (sender, args) => { if (args.KeyCode == Keys.Escape) Cancel(); };
            Deactivate += (sender, args) => Cancel();
            Shown += (sender, args) => { ready = true; };
            if (owner.Visible) owner.Activate();
        }

        private int Scale(int value) { return (int)Math.Round(value * dpi / 96.0); }

        private void Pick(object sender, MouseEventArgs args)
        {
            if (!ready || args.Button != MouseButtons.Left || cancelled || count++ > 0) return;
            int bottom = PointToScreen(args.Location).Y - original.Top;
            int minimum = Scale(120), maximum = Height - Scale(141);
            if (bottom < minimum || bottom > maximum || !WindowReady(target) || BoundsOf(target) != original ||
                Caption(target) != title || !Clear(target, original, dpi))
            { Cancel(); return; }
            Selected = Rectangle.FromLTRB(0, Scale(80), Width, bottom);
            DialogResult = DialogResult.OK;
            Close();
        }

        internal void Cancel()
        {
            if (cancelled || IsDisposed) return;
            cancelled = true; Selected = null;
            DialogResult = DialogResult.Cancel;
            if (IsHandleCreated) Close();
        }
    }

    private sealed class Session
    {
        private readonly Form owner;
        internal readonly IntPtr Window;
        internal readonly Rectangle Bounds;
        internal readonly int Dpi;
        private readonly Rectangle messages;
        internal readonly string Title;
        internal volatile bool Stopped;
        internal string Reason = "识别已停止，请手动粘贴来信。";
        private int generation;

        internal Session(Form owner, IntPtr window, Rectangle bounds, int dpi, Rectangle messages, string title)
        {
            this.owner = owner; Window = window; Bounds = bounds; Dpi = dpi; this.messages = messages; Title = title;
        }

        internal void Interrupt() { Interlocked.Increment(ref generation); }

        private bool Valid()
        {
            return !Stopped && !owner.IsDisposed && owner.Visible && owner.WindowState != FormWindowState.Minimized &&
                global::QuickAttach.Selected(owner) == Window && WindowReady(Window) &&
                BoundsOf(Window) == Bounds && Caption(Window) == Title && Clear(Window, Bounds, Dpi);
        }

        internal void Run(Action<string, Func<bool>> deliver)
        {
            if (!Valid()) return;
            using (var reader = new global::QuickVisionReader())
            {
                byte[] previous = null;
                while (Valid())
                {
                    int version = Volatile.Read(ref generation);
                    if (GetForegroundWindow() == Window && !Observe(reader, version, ref previous, deliver)) return;
                    for (int wait = 0; wait < 8 && !Stopped; wait++) Thread.Sleep(100);
                }
            }
        }

        private bool Observe(global::QuickVisionReader reader, int version, ref byte[] previous,
            Action<string, Func<bool>> deliver)
        {
            IntPtr context = SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (context == IntPtr.Zero) return false;
            try
            {
                Func<bool> fresh = () => Volatile.Read(ref generation) == version && Valid();
                byte[] digest;
                string text;
                using (var frame = Capture(Bounds, messages, Dpi, fresh))
                {
                    if (frame == null) return true;
                    digest = Digest(frame);
                    if (previous != null && previous.SequenceEqual(digest)) return true;
                    if (!fresh()) return true;
                    var age = Stopwatch.StartNew();
                    text = reader.Read(frame, Dpi);
                    if (!fresh() || age.ElapsedMilliseconds > 5000) return true;
                    if (String.IsNullOrWhiteSpace(text)) { previous = digest; return true; }
                    using (var check = Capture(Bounds, messages, Dpi, fresh))
                        if (check == null || !digest.SequenceEqual(Digest(check))) return true;
                    deliver(text, () => age.ElapsedMilliseconds <= 5000 && fresh());
                    previous = digest;
                }
                return true;
            }
            finally { SetThreadDpiAwarenessContext(context); }
        }
    }

    private static int Scale(int value, int dpi) { return (int)Math.Round(value * dpi / 96.0); }

    private static Bitmap Capture(Rectangle area, Rectangle messages, int dpi, Func<bool> ready)
    {
        if (!ready()) return null;
        var header = Rectangle.FromLTRB(Scale(6, dpi), Scale(23, dpi), area.Width - Scale(115, dpi), Scale(76, dpi));
        if (messages.Left < 0 || messages.Top < Scale(80, dpi) || messages.Right > area.Width ||
            messages.Bottom > area.Height - Scale(141, dpi) || messages.Height < Scale(120, dpi) || header.IsEmpty) return null;
        var frame = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
        bool keep = false;
        try
        {
            using (var graphics = Graphics.FromImage(frame))
            {
                foreach (var part in new[] { header, messages })
                {
                    if (!ready()) return null;
                    graphics.CopyFromScreen(area.Left + part.Left, area.Top + part.Top, part.Left, part.Top, part.Size);
                }
            }
            keep = ready();
            return keep ? frame : null;
        }
        finally { if (!keep) frame.Dispose(); }
    }

    private static byte[] Digest(Bitmap frame)
    {
        var bits = frame.LockBits(new Rectangle(Point.Empty, frame.Size), ImageLockMode.ReadOnly, frame.PixelFormat);
        try
        {
            using (var hash = SHA256.Create())
            {
                var row = new byte[frame.Width * 4];
                for (int index = 0; index < frame.Height; index++)
                {
                    Marshal.Copy(IntPtr.Add(bits.Scan0, index * bits.Stride), row, 0, row.Length);
                    hash.TransformBlock(row, 0, row.Length, row, 0);
                }
                hash.TransformFinalBlock(row, 0, 0);
                return hash.Hash;
            }
        }
        finally { frame.UnlockBits(bits); }
    }

    private static string Caption(IntPtr window)
    {
        var text = new StringBuilder(512);
        int length = GetWindowText(window, text, text.Capacity);
        return length > 0 && length < text.Capacity - 1 ? text.ToString() : null;
    }

    private static bool WindowReady(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindow(window) || !IsWindowVisible(window) || IsIconic(window)) return false;
        int pid;
        if (GetWindowThreadProcessId(window, out pid) == 0 || pid <= 0) return false;
        try
        {
            using (var process = Process.GetProcessById(pid))
                return !process.HasExited && String.Equals(process.ProcessName, "Weixin", StringComparison.OrdinalIgnoreCase) &&
                    process.MainModule.FileVersionInfo.FileVersion == "4.2.1.11" && Caption(window) != null;
        }
        catch (Exception) { return false; }
    }

    private static Rectangle BoundsOf(IntPtr window)
    {
        NativeRect rect;
        int cloaked;
        if (!IsWindowVisible(window) || IsIconic(window) || Attribute(window, 14, out cloaked, 4) != 0 || cloaked != 0 ||
            Frame(window, 9, out rect, 16) != 0) return Rectangle.Empty;
        return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    private static bool Clear(IntPtr target, Rectangle area, int dpi)
    {
        if (dpi < 72 || dpi > 384 || area.Width < Scale(300, dpi) || area.Height < Scale(340, dpi) ||
            (long)area.Width * area.Height > 16000000 || GetForegroundWindow() != target ||
            BoundsOf(target) != area || GetDpiForWindow(target) != dpi || !Screen.FromRectangle(area).Bounds.Contains(area)) return false;
        bool reached = false;
        EnumWindows(delegate(IntPtr other, IntPtr unused) {
            if (other == target) { reached = true; return false; }
            if (!IsWindowVisible(other) || IsIconic(other)) return true;
            int cloaked;
            if (Attribute(other, 14, out cloaked, 4) != 0) return false;
            if (cloaked != 0) return true;
            NativeRect rect;
            return GetWindowRect(other, out rect) && !area.IntersectsWith(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom));
        }, IntPtr.Zero);
        return reached && GetForegroundWindow() == target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { internal int Left, Top, Right, Bottom; }
    private delegate bool Visitor(IntPtr window, IntPtr unused);
    [DllImport("user32")] private static extern bool EnumWindows(Visitor callback, IntPtr unused);
    [DllImport("user32")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern int GetDpiForWindow(IntPtr window);
    [DllImport("user32")] private static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);
    [DllImport("user32")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr mode);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder buffer, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")] private static extern int Frame(IntPtr window, int key, out NativeRect rect, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")] private static extern int Attribute(IntPtr window, int key, out int value, int size);
}
