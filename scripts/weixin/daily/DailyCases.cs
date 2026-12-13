using System;
using System.Threading;
using System.Windows;
using IMHelper.App;
using IMHelper.WeixinDevice;

internal static partial class Checks
{
    private static void DailyCases()
    {
        var area = new Rect(0, 0, 400, 500);
        Check(VisibleMessages.Side(area, new Rect(50, 45, 90, 28)) == false &&
            VisibleMessages.Side(area, new Rect(260, 120, 90, 28)) == true &&
            !VisibleMessages.Side(area, new Rect(120, 45, 160, 28)).HasValue &&
            !VisibleMessages.Side(area, new Rect(-4, 45, 55, 28)).HasValue, "direction");
        using (var stop = new CancellationTokenSource())
        using (var access = new CancellationTokenSource())
        {
            var scope = new DesktopScope("acct", "peer", false, false, stop.Token);
            scope.Protect(plugin => access.Token);
            int reads = 0;
            var target = new Target(new IntPtr(78), 11, Kind.Chat, "合成窗口", 213, 21);
            var grant = new DailyGrant(target, 3, stop.Token, (item, version) => item == target && version == 3,
                () => true, () => false);
            var preview = new DailyPreview(grant, DailyChannel.Uia, new Snapshot(target.Caption, new Bubble(false, "合成")), stop.Token);
            var modules = new DesktopModules();
            var driver = (WriteDriver)modules.WriteDriver;
            var daily = modules.Observers["微信日常 · 独立授权"];
            using (var observing = (PreviewSession)daily(scope))
            {
                Check(driver.PreviewFor(scope) == observing && observing.Current == null && reads == 0 &&
                    !grant.Allows(DailyChannel.Ocr), "idle");
                observing.Attach(new CancellationTokenSource(), () => { reads++; return preview; }, item => item == preview);
                var chat = observing.Current;
                Check(chat != null && chat.Identity == null && chat.Baseline && chat.Window == target.Handle &&
                    observing.Recheck(chat) && observing.Current == chat, "local baseline");
                var turn = new DesktopTurn(scope, chat.Window, chat.Generation, chat.View, scope.Stop, true);
                Check(!modules.Publish(turn) && !turn.Verified && driver.Inspect(turn) == null, "no publishing");
                access.Cancel();
                Check(!observing.Recheck(chat) && observing.Current == null && reads == 1 &&
                    driver.PreviewFor(scope) == null && observing.Quiescent, "privacy stop");
            }
            var restricted = new DesktopScope("acct", "文件传输助手", false, false, stop.Token);
            using (var observing = daily(restricted))
                Check(driver.PreviewFor(restricted) == null && observing.Current == null, "restricted daily");
            var manual = new DesktopScope("acct", "peer", false, false, stop.Token);
            using (var observing = (PreviewSession)daily(manual))
            {
                observing.Revoke();
                Check(!observing.Available && observing.Current == null && driver.PreviewFor(manual) == null, "manual stop");
            }
        }
        Console.WriteLine("synthetic daily local-only preview + revocation pass");
    }
}
