using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static partial class Probe
{
    private sealed class SyntheticWindow : Form
    {
        internal int Reads;
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x000D || message.Msg == 0x003D) Reads++;
            base.WndProc(ref message);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();

    [DllImport("kernel32.dll")]
    private static extern int GetCurrentThreadId();

    private static void Focus()
    {
        using (var bound = new SyntheticWindow())
        using (var other = new SyntheticWindow())
        using (var process = Process.GetCurrentProcess())
        {
            bound.Show();
            var target = New("Target", bound.Handle, process.Id, Enum.Parse(ProductType("Kind"), "Chat"),
                "synthetic", process.StartTime.ToUniversalTime().Ticks, GetCurrentThreadId());
            int identityReads = 0;
            Func<bool> authorized = () => { identityReads++; return true; };
            var device = New("IMHelper.WeixinDevice.UiaChat", target, authorized, (Func<bool>)(() => true), null, null, null);
            other.Show();
            other.Activate();
            if (GetActiveWindow() != other.Handle) throw new InvalidOperationException();
            int before = other.Reads;
            object reading = Call(device, "Read");
            Check("focus.noOtherWindowData", reading == null && other.Reads == before);
            Check("focus.checkBeforeIdentity", identityReads == 0);
        }
        string page = File.ReadAllText(Path.Combine("observer", "WeixinAdapter", "DesktopAdapter.cs"));
        string preflight = File.ReadAllText(Path.Combine("observer", "WeixinAdapter", "Preflight.cs"));
        if (page.Contains("await Task.Delay(5000") && page.Contains("preflight.Check(scope, () =>") &&
            preflight.Contains("var target = Foreground(scope)")) Check("P1.delayedUnboundForeground", false);
        else Console.WriteLine("INFO delayedBinding=reviewRequired");
    }
}
