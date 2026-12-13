using System;
using System.Threading;
using IMHelper.App;
using IMHelper.Decisions;
using IMHelper.WeixinDevice;

internal static partial class Checks
{
    private static void Check(bool passed, string test)
    {
        if (!passed) throw new InvalidOperationException(test);
    }

    private static Reading Sample(int round = 1)
    {
        return new Reading { Target = new Stamp("acct", "group", round, round, 2, 1, 1, true, "member"),
            Window = new IntPtr(8), ProcessStart = 12, InputId = "edit", Continuous = true,
            AutoAllowed = true, WriteAllowed = true, GroupVerified = true, PublicOnly = true, AbsolutePositionVerified = true,
            Received = DateTime.UtcNow, Unanswered = true,
            Rows = new[] { new Message(round, "member", "你好", Mark.Member, "acct") } };
    }

    private static void Proof()
    {
        using (var stop = new CancellationTokenSource())
        {
            var modules = new DesktopModules();
            var target = new DesktopScope("acct", "文件传输助手", false, false, stop.Token);
            using (var reader = modules.Observers["普通微信 · 结构化核验"](target))
                Check(modules.Pages.ContainsKey("微信设备") && modules.WriteDriver is WriteDriver && reader.Current == null &&
                    modules.WriteDriver.Inspect(null) == null, "registration");
            var scope = new DesktopScope("acct", "group", true, false, stop.Token);
            var frame = Sample();
            using (var observer = new VerifiedChat(scope, () => frame))
            {
                var first = observer.Current;
                Check(first.Baseline && first == observer.Current && first.Identity.Valid(scope), "baseline");
                frame = Sample(2);
                var second = observer.Current;
                Check(first.Identity.Revoked.IsCancellationRequested && !second.Baseline, "live");
                Check(second.Identity.SourcePosition == 2, "absolute position");
                Check(frame.Context(false).Round.Mention == Mention.DirectVerified, "member");
                foreach (Mark mark in Enum.GetValues(typeof(Mark)))
                    Check(new Message(1, "member", "@acct", mark, mark == Mark.Member ? "other" : "acct")
                        .Classify("acct") != Mention.DirectVerified, "ambiguous");
                frame = Sample(2);
                frame.Rows = new[] { new Message(2, "member", "你好", Mark.Member, "acct", "@acct") };
                Check(!observer.Recheck(second) && second.Identity.Revoked.IsCancellationRequested &&
                    frame.Context(false).Round.Mention == Mention.Quoted, "quote");
                frame.Rows = new[] { new Message(1, "other", "你好", Mark.Plain), frame.Rows[0] };
                Check(observer.Current == null, "speaker");
                frame = Sample(3);
                frame.Target = new Stamp("other", "group", 3, 3, 2, 1, 1, true, "member");
                Check(observer.Current == null, "account");
                frame = Sample(4);
                frame.AbsolutePositionVerified = false;
                var restored = observer.Current;
                Check(restored.Baseline && restored.Identity.SourcePosition == 0 && !frame.Context(false).Authorized,
                    "unknown position");
                stop.Cancel();
                Check(!restored.Identity.Valid(scope) && observer.Current == null, "stop");
            }
        }
        Console.WriteLine("synthetic identity + mention pass");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Proof(); Restricted(); Roots(); Submissions(); Discovery(); Privacy(); DailyCases();
            if (args.Length == 1 && args[0] == "--synthetic-window") Window();
            return 0;
        }
        catch (Exception failure) { Console.WriteLine("failed: " + failure.GetType().Name + " " + failure.StackTrace); return 1; }
    }
}
