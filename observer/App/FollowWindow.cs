using System;
using System.Drawing;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal sealed class FollowWindow : Form
    {
        private readonly ConsoleWindow console;
        private readonly ReplyPane pane;
        private readonly Control home;
        private readonly Button edge = Ui.Button("助手 ‹", true);
        private bool expanded;
        private IntPtr attached;

        internal FollowWindow(ConsoleWindow console, ReplyPane pane, Control home = null)
        {
            this.console = console; this.pane = pane;
            this.home = home ?? console.Session;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = Color.White;
            edge.Dock = DockStyle.Fill; edge.AutoSize = false;
            edge.Click += delegate { expanded = true; Follow(attached); };
            Controls.Add(edge);
            FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (args.CloseReason == CloseReason.UserClosing)
                {
                    args.Cancel = true; Embed(); console.Show(); console.Activate();
                }
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        internal void Embed()
        {
            attached = IntPtr.Zero; expanded = false;
            if (pane.Parent == this) { home.Controls.Add(pane); pane.Visible = true; pane.BringToFront(); }
            Hide();
        }

        internal bool Follow(IntPtr target)
        {
            if (target == IntPtr.Zero) { Embed(); return true; }
            var area = Desktop.Bounds(target);
            var foreground = Desktop.GetForegroundWindow();
            int dpi = Desktop.GetDpiForWindow(target);
            if (area.IsEmpty || dpi <= 0) { Embed(); return false; }
            if (foreground == console.Handle) { Embed(); return true; }
            if (foreground != target && (!IsHandleCreated || foreground != Handle)) { Hide(); return true; }
            if (attached != target) expanded = false;
            attached = target;
            var work = Screen.FromRectangle(area).WorkingArea;
            Rectangle slot = Sidebar.Place(area, work, dpi);
            var visible = Rectangle.Intersect(work, area);
            if (visible.IsEmpty) { Hide(); return false; }
            bool folded = slot.IsEmpty && !expanded;
            if (slot.IsEmpty)
            {
                int width = Math.Min(visible.Width, (folded ? 70 : 360) * dpi / 96);
                int height = Math.Min(visible.Height, (folded ? 40 : 480) * dpi / 96);
                slot = new Rectangle(visible.Right - width, visible.Top, width, height);
            }
            if (pane.Parent != this) Controls.Add(pane);
            edge.Visible = folded; pane.Visible = !folded;
            if (Bounds != slot) Bounds = slot;
            if (!Visible) Show();
            return true;
        }
    }
}
