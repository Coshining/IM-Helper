using System;
using System.Threading;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Desktop.SetProcessDpiAwarenessContext(new IntPtr(-4));
            bool created;
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\IMHelper.ReadOnly.Stop", out created))
            {
                if (!created || args.Length != 1) return 2;
                if (args[0] == "Discover") Weixin.Report();
                else if (args[0] == "Test") { StateChecks.Run(); LayoutChecks.Run(); VisionChecks.Run(); }
                else if (args[0] == "Sample") VisionChecks.Sample();
                else return 2;
                return 0;
            }
        }
        catch (Exception failure)
        {
            Audit.Write("failed type=" + failure.GetType().Name);
            return 1;
        }
    }
}
