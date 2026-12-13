using System;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Desktop.SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            bool created;
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\IMHelper.ReadOnly.Stop", out created))
            {
                if (!created || args.Length != 1) return 2;
                if (args[0] == "Discover") Weixin.Report();
                else if (args[0] == "Test")
                {
                    StateChecks.Run();
                    LayoutChecks.Run();
                    VisionChecks.Run();
                    ParallelChecks.Run();
                }
                else if (args[0] == "Sample") VisionChecks.Sample();
                else if (args[0] == "LiveCheck") LiveCheck.Run(stop);
                else if (args[0] == "Demo" || args[0] == "Assistant" || args[0] == "Weixin" || args[0] == "PairCheck")
                {
                    using (var host = new Host(args[0], stop)) Application.Run(host);
                }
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
