using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

internal sealed class Sidebar : Form
{
    private readonly Timeline timeline;
    private readonly string source;
    private float scale = 1;
    private string status = "等待识别";
    private bool collapsed;
    private bool expanded;
    private Rectangle edge;
    private static readonly Color Ink = Color.FromArgb(30, 42, 50);
    private static readonly Color Muted = Color.FromArgb(89, 105, 115);
    private static readonly Color Accent = Color.FromArgb(0, 112, 87);

    internal Sidebar(Timeline timeline, string source)
    {
        this.timeline = timeline;
        this.source = source;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Text = "IM-Helper 只读预览";
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            var options = base.CreateParams;
            options.ExStyle |= 0x08000080;
            return options;
        }
    }

    internal static Rectangle Place(Rectangle window, Rectangle work, int dpi)
    {
        return Place(window, work, dpi, Enumerable.Empty<Rectangle>());
    }

    internal static Rectangle Place(Rectangle window, Rectangle work, int dpi, IEnumerable<Rectangle> blocked)
    {
        if (window.IsEmpty || dpi <= 0) return Rectangle.Empty;
        int width = 360 * dpi / 96;
        int gap = 8 * dpi / 96;
        foreach (int left in new[] { window.Right + gap, window.Left - width - gap })
        {
            var panel = new Rectangle(left, window.Top, width, window.Height);
            if (work.Contains(panel) && !blocked.Any(panel.IntersectsWith)) return panel;
        }
        return Rectangle.Empty;
    }

    internal void Fold(Rectangle area, int dpi)
    {
        if (area.IsEmpty || dpi <= 0) { Hide(); return; }
        scale = dpi / 96f;
        int width = (int)(68 * scale);
        edge = new Rectangle(area.Right - width, area.Top + (int)(56 * scale), width, (int)(40 * scale));
        collapsed = true;
        ShowEdge();
    }

    private void ShowEdge()
    {
        var rect = expanded ? new Rectangle(edge.Right - (int)(285 * scale), edge.Top,
            (int)(285 * scale), (int)(105 * scale)) : edge;
        if (Bounds != rect) Bounds = rect;
        if (!Visible) Show();
        Invalidate();
    }

    protected override void OnClick(EventArgs args)
    {
        if (collapsed) { expanded = !expanded; ShowEdge(); }
        base.OnClick(args);
    }

    internal void Display(Rectangle panel, int dpi, string label)
    {
        if (panel.IsEmpty) { Hide(); return; }
        collapsed = expanded = false;
        scale = dpi / 96f;
        status = label;
        if (Bounds != panel) Bounds = panel;
        if (!Visible) Show();
        Invalidate();
    }

    private void Label(Graphics canvas, string text, int top, int size, Color color, bool bold = false, int left = 22)
    {
        using (var font = new Font("Microsoft YaHei UI", size * scale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
        {
            var rect = new Rectangle((int)(left * scale), (int)(top * scale), Width - (int)((left + 19) * scale), (int)((size + 12) * scale));
            TextRenderer.DrawText(canvas, text, font, rect, color, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var canvas = paint.Graphics;
        int height = (int)(Height / scale);
        canvas.DrawRectangle(Pens.LightGray, 0, 0, Width - 1, Height - 1);
        using (var green = new SolidBrush(Accent)) canvas.FillRectangle(green, 1, 1, Width - 2, 3 * scale);
        if (collapsed)
        {
            Label(canvas, expanded ? "跟窗已暂停  ·  点击收起" : "助手 ‹", 9, 14, Accent, true, 9);
            if (expanded)
            {
                Label(canvas, "两侧空间不足，请还原或移动聊天窗。", 40, 13, Ink, false, 9);
                Label(canvas, "恢复后会重新核对聊天内容。", 65, 13, Muted, false, 9);
            }
            return;
        }
        Label(canvas, "IM-Helper", 18, 15, Ink, true);
        Label(canvas, "微信  /  只读", 18, 13, Accent, true, 248);
        var view = timeline.Current;
        Label(canvas, view == null ? "等待确认会话" : view.Title, 55, 21, Ink, true);
        Label(canvas, source + "  ·  " + status, 94, 13, Muted);
        canvas.DrawLine(Pens.Gainsboro, 22 * scale, 132 * scale, Width - 22 * scale, 132 * scale);
        if (view != null)
        {
            string summary = timeline.Baseline ? "首次或恢复" : "新增 " + timeline.Added;
            Label(canvas, "可见文字  " + view.Rows.Length + "   ·   " + summary, 150, 14, Ink, true);
            int start = Math.Max(0, view.Rows.Length - Math.Max(0, (height - 251) / 66));
            for (int index = start; index < view.Rows.Length; index++)
            {
                int top = 192 + (index - start) * 66;
                var row = view.Rows[index];
                Label(canvas, row.Own ? "本人" : "对方", top, 12, row.Own ? Accent : Color.SteelBlue, true);
                Label(canvas, row.Text.Replace('\n', ' '), top + 21, 15, Ink);
            }
            Label(canvas, "观察于 " + timeline.Updated.ToString("HH:mm:ss") + "   ·   账号未核验", height - 40, 12, Muted);
        }
    }
}
