using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

internal sealed class Demo : Form, IWindowSource
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private int previous = -1;
    internal Bitmap Frame { get; private set; }
    protected override bool ShowWithoutActivation { get { return true; } }

    internal Demo()
    {
        Text = "IM-Helper  ·  模拟聊天窗";
        StartPosition = FormStartPosition.Manual;
        var work = Screen.PrimaryScreen.WorkingArea;
        Bounds = new Rectangle(work.Left + 24, work.Top + 24, Math.Min(610, work.Width / 2), Math.Min(675, work.Height - 48));
        BackgroundImageLayout = ImageLayout.Zoom;
        BackColor = Color.FromArgb(30, 30, 31);
        UpdateFrame();
        Show();
    }

    internal void UpdateFrame()
    {
        int count = 1 + (int)(clock.Elapsed.TotalSeconds / 4) % 3;
        if (previous == count) return;
        previous = count;
        var old = Frame;
        Frame = VisionChecks.Fixture(false, count);
        BackgroundImage = Frame;
        if (old != null) old.Dispose();
    }

    public List<Target> Discover()
    {
        return new List<Target> { new Target(Handle, Process.GetCurrentProcess().Id, Kind.Chat, "文件传输助手") };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Frame != null) { Frame.Dispose(); Frame = null; }
        base.Dispose(disposing);
    }
}
