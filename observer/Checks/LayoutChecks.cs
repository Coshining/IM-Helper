using System.Drawing;

internal static class LayoutChecks
{
    internal static void Run()
    {
        var screen = new Rectangle(-1920, 0, 1920, 1040);
        var chat = new Rectangle(-1800, 100, 760, 700);
        var right = Sidebar.Place(chat, screen, 96);
        StateChecks.Require(right == new Rectangle(-1032, 100, 360, 700), "right");
        chat.X = -790;
        var left = Sidebar.Place(chat, screen, 144);
        StateChecks.Require(left == new Rectangle(-1342, 100, 540, 700), "left");
        StateChecks.Require(Sidebar.Place(screen, screen, 192).IsEmpty, "maximize");
        var before = Desktop.GetForegroundWindow();
        using (var panel = new Sidebar(new Timeline(), "模拟"))
        {
            var desktop = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            var location = new Rectangle(desktop.Left + 10, desktop.Top + 10, 360, 410);
            panel.Display(location, 96, "模拟");
            panel.Refresh();
            StateChecks.Require(panel.Visible && panel.Bounds == location, "visible");
            panel.Display(Rectangle.Empty, 96, "");
            StateChecks.Require(!panel.Visible && Desktop.GetForegroundWindow() == before, "no_focus");
        }
        foreach (int dpi in new[] { 96, 120, 144, 192 })
        {
            var visible = Desktop.ReadableArea(new Size(600 * dpi / 96, 641 * dpi / 96), dpi);
            StateChecks.Require(!visible.Contains(50, 530 * dpi / 96) && visible.Contains(50, 40 * dpi / 96), "exclude_input");
        }
        Audit.Write("layout checks=5 input_scales=4 passed");
    }
}
