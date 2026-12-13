#if LOCAL_WINDOW_TEST
using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

internal static class LifetimeCheck
{
    [STAThread]
    private static int Main()
    {
        using (var form = new Form())
        using (var process = Process.GetCurrentProcess())
        {
            int pid;
            int thread = Desktop.GetWindowThreadProcessId(form.Handle, out pid);
            long started = process.StartTime.ToUniversalTime().Ticks;
            var target = new Target(form.Handle, pid, Kind.Chat, "fixture", started, thread);
            var recycled = new Target(form.Handle, pid, Kind.Chat, "fixture", started + 1, thread);
            if (pid != process.Id || !WindowLifetime.SameProcess(target) || WindowLifetime.SameProcess(recycled)) return 1;
            using (var life = new WindowLifetime(target))
            {
                if (!life.Active) return 2;
                form.Dispose();
                var timer = Stopwatch.StartNew();
                while (life.Active && timer.ElapsedMilliseconds < 2000)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
                if (life.Active) return 3;
            }
        }
        Console.WriteLine("PASS local hidden window process batch, registration and destroy event");
        return 0;
    }
}
#endif
