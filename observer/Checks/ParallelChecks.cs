using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

internal static class ParallelChecks
{
    private static Target Mock(Form form, Kind kind)
    {
        return new Target(form.Handle, Process.GetCurrentProcess().Id, kind, "文件传输助手");
    }

    private static void Poll(Watch first, Bitmap main, Watch second, Bitmap chat, int expected)
    {
        var clock = Stopwatch.StartNew();
        var area = new Rectangle(0, 0, 600, 641);
        do
        {
            first.Tick(area, Rectangle.Empty, main);
            second.Tick(area, Rectangle.Empty, chat);
            if (first.Preview != null && first.Preview.Rows.Length == expected && second.Preview != null) return;
            Thread.Sleep(50);
        } while (clock.ElapsedMilliseconds < 16000);
        StateChecks.Require(false, "dual_timeout");
    }

    internal static void Run()
    {
        using (var main = new Form())
        using (var chat = new Form())
        using (var first = new Watch(Mock(main, Kind.Main), true))
        using (var second = new Watch(Mock(chat, Kind.Chat), true))
        using (var one = VisionChecks.Fixture(true, 1))
        using (var two = VisionChecks.Fixture(true, 2))
        using (var three = VisionChecks.Fixture(false, 3))
        {
            Poll(first, one, second, three, 1);
            var steady = second.Preview;
            StateChecks.Require(steady.Rows.Length == 3 && !steady.Rows[2].Own, "dual_initial");
            Poll(first, two, second, three, 2);
            StateChecks.Require(first.Added == 1 && second.Preview == steady, "dual_increment");
            first.Interrupt();
            StateChecks.Require(first.Preview == null && second.Preview == steady, "dual_paused");
            Poll(first, two, second, three, 2);
            StateChecks.Require(first.Added == 0 && second.Preview == steady, "dual_resume");
        }
        Audit.Write("parallel checks=4 passed");
    }
}
