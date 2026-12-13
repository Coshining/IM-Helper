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

    internal static Bitmap Capture(Target target, Rectangle area)
    {
        if (!Clear(target, area)) return null;
        var image = new Bitmap(area.Width, area.Height);
        try
        {
            using (var graphics = Graphics.FromImage(image))
                graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
            if (Clear(target, area)) return image;
        }
        catch (System.ComponentModel.Win32Exception) { }
        image.Dispose();
        return null;
    }
}
