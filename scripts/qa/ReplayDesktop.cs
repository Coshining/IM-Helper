using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class ReplayClock
{
    internal static DateTime UtcNow = new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);
}

internal sealed class Screen
{
    internal Rectangle WorkingArea = new Rectangle(0, 0, 2560, 1400);
    internal Rectangle Bounds { get { return WorkingArea; } }
    internal static Screen FromRectangle(Rectangle area) { return new Screen(); }
}

internal sealed class Surface
{
    internal readonly Target Target;
    internal Rectangle Area;
    internal int Dpi = 96;
    internal int Reads;
    internal byte Frame;

    internal Surface(int handle, Kind kind, string caption, Rectangle area, byte frame, int pid = 1)
    {
        Target = new Target(new IntPtr(handle), pid, kind, caption);
        Area = area;
        Frame = frame;
    }
}

internal static partial class Desktop
{
    internal static readonly List<Surface> Layers = new List<Surface>();
    internal static IntPtr Foreground;
    internal static IntPtr GetForegroundWindow() { return Foreground; }
    private static Surface Find(IntPtr handle) { return Layers.FirstOrDefault(item => item.Target.Handle == handle); }
    internal static Rectangle Bounds(IntPtr handle)
    {
        var window = Find(handle);
        return window == null ? Rectangle.Empty : window.Area;
    }
    internal static int GetDpiForWindow(IntPtr handle) { return Find(handle) == null ? 0 : Find(handle).Dpi; }
    private static string Caption(IntPtr handle) { return Find(handle).Target.Caption; }
    private static void GetWindowThreadProcessId(IntPtr handle, out int pid) { pid = Find(handle).Target.Pid; }
    private static void EnumWindows(Func<IntPtr, IntPtr, bool> visit, IntPtr unused)
    {
        foreach (var layer in Layers) if (!visit(layer.Target.Handle, unused)) break;
    }
    internal static Bitmap Capture(Target target, Rectangle area)
    {
        var window = Find(target.Handle);
        window.Reads++;
        return new Bitmap(1, 1) { Tag = window.Frame };
    }
}

internal sealed partial class Weixin
{
    public List<Target> Discover() { return Desktop.Layers.Select(layer => layer.Target).ToList(); }
}

internal sealed class Recognizer : IDisposable
{
    internal static readonly Dictionary<byte, Snapshot> Frames = new Dictionary<byte, Snapshot>();
    internal static byte[] Encode(Bitmap frame) { return new[] { (byte)frame.Tag }; }
    internal Snapshot Read(Kind kind, int dpi, byte[] bytes) { return Frames[bytes[0]]; }
    public void Dispose() { }
}

internal class Form : System.Windows.Forms.Form
{
    public new bool Visible { get; private set; }
    public new Rectangle Bounds { get; set; }
    public new void Show() { Visible = true; }
    public new void Hide() { Visible = false; }
    public new void Invalidate() { }
    internal bool NoActivation { get { return ShowWithoutActivation && (CreateParams.ExStyle & 0x08000000) != 0; } }
}

internal static class SystemEvents
{
    public static event SessionSwitchEventHandler SessionSwitch;
    internal static void Change(SessionSwitchReason reason)
    {
        SessionSwitch(null, new SessionSwitchEventArgs(reason));
    }
}

internal static class Audit { internal static void Write(string message) { } }
internal sealed class Demo : IWindowSource, IDisposable
{
    public List<Target> Discover() { throw new NotSupportedException(); }
    internal bool IsDisposed { get { return false; } }
    internal Bitmap Frame { get { throw new NotSupportedException(); } }
    internal void UpdateFrame() { throw new NotSupportedException(); }
    public void Dispose() { }
}
internal sealed class PairCheck
{
    internal bool Finished { get { return false; } }
    internal void Check(Watch watch, Rectangle area) { throw new NotSupportedException(); }
}
