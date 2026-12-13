using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static partial class Probe
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attributes);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);

    private static int Main()
    {
        var isolated = CreateDesktop("IMHelperQA" + Guid.NewGuid().ToString("N"), IntPtr.Zero, IntPtr.Zero, 0, 0xC3, IntPtr.Zero);
        if (isolated == IntPtr.Zero) { Console.WriteLine("ERROR desktop.create"); return 1; }
        int result = 1;
        try
        {
            var worker = new Thread(() => {
                if (!SetThreadDesktop(isolated)) { Console.WriteLine("ERROR desktop.attach=" + Marshal.GetLastWin32Error()); return; }
                Console.WriteLine("INFO desktop=isolated");
                try { result = Inspect(); }
                catch (Exception error) { Console.WriteLine("ERROR worker=" + error.GetBaseException().GetType().Name); }
            });
            worker.IsBackground = true;
            worker.Start();
            if (!worker.Join(TimeSpan.FromSeconds(30))) { Console.WriteLine("ERROR desktop.timeout"); return 1; }
            return result;
        }
        finally { CloseDesktop(isolated); }
    }

    private static void Host()
    {
        using (var scenario = new Scenario("desktop"))
        using (var stop = new ManualResetEvent(false))
        {
            object desktop = New("DesktopModules");
            desktop.GetType().GetProperty("Actions", Instance).SetValue(desktop, scenario.Actions, null);
            using (var host = (ApplicationContext)New("DesktopHost", stop, desktop, true))
            {
                var console = (Form)Get(host, "Console");
                var pane = (Control)Get(host, "Pane");
                var start = (Button)Get(console, "Start");
                var menu = (ContextMenuStrip)Get(host, "Menu");
                var mode = (ComboBox)Get(console, "Mode");
                var title = (Label)Get(pane, "Title");
                var status = (Label)Get(console, "Status");
                Check("host.optIn", mode.SelectedIndex == 0 && Get(host, "observer") == null && Get(host, "scope") == null);
                if (mode.SelectedIndex != 0) throw new InvalidOperationException();
                start.PerformClick();
                Check("host.demo", Get(host, "observer") == null && (bool)Get(Get(host, "scope"), "Synthetic") &&
                    ((TextBox)Get(pane, "Body")).Text.Contains("周六"));
                Command(pane, "Manage").PerformClick();
                var first = Get(host, "scope");
                scenario.Tick(1, first);
                ((Button)Get(console, "Next")).PerformClick();
                Check("host.managedCount", status.Text.Contains("托管 1") && ((Label)Get(pane, "Feedback")).Text.Contains("秒"));
                string previous = title.Text;
                ((Button)Get(console, "Switch")).PerformClick();
                scenario.Tick(7, first);
                var ledger = (IMHelper.Decisions.DecisionEngine)Get(scenario.Route(first), "engine");
                Check("host.switchCancels", title.Text != previous && (int)Get(scenario.Actions, "Managed") == 0 &&
                    ledger.History((string)Get(first, "Contact")).Length == 0);
                ((Button)Get(console, "Next")).PerformClick();
                ((Button)Get(console, "Next")).PerformClick();
                Check("host.pendingCount", status.Text.Contains("待办 1") && ledger.Inbox().Length == 1);
                menu.Items[1].PerformClick();
                Check("T19.globalPause", Get(host, "scope") == null && Get(pane, "Current") == null &&
                    ((TextBox)Get(pane, "Body")).Text.Length == 0 && status.Text.Contains("重新启用"));
                mode.SelectedIndex = 1;
                start.PerformClick();
                Check("host.emptyScopeDenied", Get(host, "scope") == null && status.Text.Contains("填写"));
                ((Button)Get(console, "Exit")).PerformClick();
                Check("host.exit", (bool)Get(host, "exiting"));
            }
        }
    }
}
