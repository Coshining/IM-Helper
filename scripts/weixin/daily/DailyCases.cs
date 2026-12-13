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
            using (var observing = new PreviewSession(scope, () => true))
            {
                Check(observing.Current == null && reads == 0 && !grant.Allows(DailyChannel.Ocr), "idle");
                observing.Attach(new CancellationTokenSource(), () => { reads++; return preview; }, item => item == preview);
                var chat = observing.Current;
                Check(chat != null && chat.Identity == null && chat.Baseline && chat.Window == target.Handle &&
                    observing.Recheck(chat) && observing.Current == chat, "local baseline");
                access.Cancel();
                Check(!observing.Recheck(chat) && observing.Current == null && reads == 1, "privacy stop");
            }
            var restricted = new DesktopScope("acct", "文件传输助手", false, false, stop.Token);
            using (var observing = new PreviewSession(restricted, () => true))
                Check(!observing.Available && observing.Current == null, "restricted daily");
        }
        Console.WriteLine("synthetic daily local-only preview + revocation pass");
    }
}
