using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class Desktop
{
    internal delegate bool Visitor(IntPtr window, IntPtr parameter);
    [DllImport("user32")] internal static extern bool EnumWindows(Visitor callback, IntPtr parameter);
    [DllImport("user32")] internal static extern int GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] internal static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] internal static extern int GetDpiForWindow(IntPtr window);
    [DllImport("user32")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder buffer, int size);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder buffer, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int Frame(IntPtr window, int key, out NativeRect rect, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int Attribute(IntPtr window, int key, out int value, int size);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Window;
        public uint Id;
        public UIntPtr Word;
        public IntPtr Data;
        public uint Time;
        public Point Location;
        public uint Reserved;
    }

    [DllImport("user32", EntryPoint = "PeekMessageW")]
    private static extern bool PeekMessage(out NativeMessage message, IntPtr window, uint first, uint last, uint flags);

    internal static void PollWindowEvents()
    {
        NativeMessage unused;
        PeekMessage(out unused, IntPtr.Zero, 0, 0, 0x0002);
    }

    internal static string Caption(IntPtr window, bool className = false)
    {
        var buffer = new StringBuilder(512);
        if (className) GetClassName(window, buffer, buffer.Capacity);
        else GetWindowText(window, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    internal static Rectangle Bounds(IntPtr window)
    {
        NativeRect rect;
        int cloaked;
        if (!IsWindowVisible(window) || IsIconic(window) || Attribute(window, 14, out cloaked, 4) != 0 ||
            cloaked != 0 || Frame(window, 9, out rect, 16) != 0) return Rectangle.Empty;
        return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    internal static bool Clear(Target target, Rectangle area)
    {
        if (target.Kind == Kind.Unknown || !WindowLifetime.SameProcess(target)) return false;
        int pid;
        GetWindowThreadProcessId(target.Handle, out pid);
        if (pid != target.Pid || Bounds(target.Handle) != area || Caption(target.Handle) != target.Caption ||
            area.Width < 320 || area.Height < 300 || !Screen.FromRectangle(area).Bounds.Contains(area)) return false;
        bool reached = false;
        EnumWindows(delegate(IntPtr window, IntPtr unused) {
            if (window == target.Handle) { reached = true; return false; }
            var other = Bounds(window);
            return other.IsEmpty || !area.IntersectsWith(other);
        }, IntPtr.Zero);
        return reached;
    }

    internal static Rectangle ReadableArea(Size size, int dpi)
    {
        int header = 20 * dpi / 96;
        int bottom = size.Height - (int)Math.Round(141.0 * dpi / 96);
        return Rectangle.FromLTRB(0, header, size.Width, bottom);
    }

    internal static Bitmap Capture(Target target, Rectangle area)
    {
        if (!Clear(target, area)) return null;
        int dpi = GetDpiForWindow(target.Handle);
        var region = ReadableArea(area.Size, dpi);
        if (dpi <= 0 || region.Height < 100) return null;
        var image = new Bitmap(area.Width, area.Height);
        try
        {
            using (var graphics = Graphics.FromImage(image))
                graphics.CopyFromScreen(area.Left, area.Top + region.Top, 0, region.Top, region.Size);
            if (Clear(target, area) && GetDpiForWindow(target.Handle) == dpi) return image;
        }
        catch (System.ComponentModel.Win32Exception) { }
        image.Dispose();
        return null;
    }
}
