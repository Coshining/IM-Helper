#if OBSERVATION_REPLAY
using System;
using System.Drawing;
using System.Threading;
using IMHelper.App;
using Microsoft.Win32;

internal static class DailyReplay
{
    private static void Check(bool condition, string name)
    {
        Console.WriteLine((condition ? "PASS daily." : "FAIL daily.") + name);
        if (!condition) throw new InvalidOperationException(name);
    }

    private static DailyGrant Grant(Surface surface, CancellationToken lost, bool uia = true, bool ocr = false)
    {
        return new DailyGrant(surface.Target, 19, lost, (target, generation) =>
            generation == 19 && target == surface.Target && Desktop.Layers.Contains(surface), () => uia, () => ocr);
    }

    internal static void Run(Surface main)
    {
        using (var stop = new CancellationTokenSource())
        using (var privacy = new CancellationTokenSource())
        using (var lost = new CancellationTokenSource())
        {
            var scope = new DesktopScope("account", "contact", false, false, stop.Token);
            scope.Protect(plugin => plugin == "weixin" ? privacy.Token : new CancellationToken(true));
            var restricted = new DesktopScope("account", "contact", false, false, stop.Token, main.Target.Handle);
            int reads = 0;
            Func<Target, Snapshot> decode = target => { reads++; return Recognizer.Frames[main.Frame]; };
            var grant = Grant(main, lost.Token);
            Check(DailyObservation.Open(restricted, grant, DailyChannel.Uia, decode) == null &&
                DailyObservation.Open(restricted, Grant(main, lost.Token, true, true), DailyChannel.Ocr, null) == null,
                "restricted");
            Check(DailyObservation.Open(scope, grant, DailyChannel.Ocr, null) == null &&
                DailyObservation.Open(scope, Grant(main, lost.Token, false, true), DailyChannel.Ocr, null) == null &&
                DailyObservation.Open(scope, Grant(main, CancellationToken.None), DailyChannel.Uia, decode) == null &&
                DailyObservation.Open(scope, grant, DailyChannel.Uia, null) == null && reads == 0 && main.Reads == 0,
                "separateConsent");
            var other = new Surface(2, Kind.Chat, "A", new Rectangle(1100, 0, 600, 640), 1);
            Desktop.Layers.Add(other);
            using (var source = DailyObservation.Open(scope, grant, DailyChannel.Uia, decode))
            using (var second = DailyObservation.Open(scope, Grant(other, stop.Token), DailyChannel.Uia,
                target => new Snapshot("A", new Bubble(true, "other"))))
            {
                Check(source.Discover() == main.Target && second.Discover() == null && reads == 0, "scopedDiscovery");
                var preview = source.Read();
                Check(preview.Generation == 19 && preview.Target == main.Target && source.Recheck(preview) &&
                    !preview.View.Rows[0].Own && main.Reads == 0, "uiaOnly");
                preview.View.Rows[0] = null;
                Check(preview.View.Rows[0] != null, "snapshotCopy");
                main.Frame = 2;
                Check(!source.Recheck(preview) && preview.Revoked.IsCancellationRequested && preview.View == null,
                    "frameRevoked");
                preview = source.Read();
                Desktop.Foreground = other.Target.Handle;
                Check(!source.Recheck(preview) && preview.Revoked.IsCancellationRequested, "blur");
                var independent = second.Read();
                lost.Cancel();
                Check(independent.View.Rows[0].Own && second.Recheck(independent) && source.Read() == null,
                    "independent");
                Desktop.Layers[1] = new Surface(2, Kind.Chat, "A", other.Area, 1);
                WindowLifetime.Deliver();
                Check(independent.Revoked.IsCancellationRequested && second.Read() == null, "destroy");
            }
            Desktop.Layers.RemoveAt(1);
            Desktop.Foreground = main.Target.Handle;
            main.Frame = 1;
            bool consent = true;
            var temporary = new DailyGrant(main.Target, 20, stop.Token, (target, generation) =>
                target == main.Target && generation == 20, () => consent, null);
            using (var source = DailyObservation.Open(scope, temporary, DailyChannel.Uia, target => {
                consent = false;
                return Recognizer.Frames[main.Frame];
            }))
            {
                Check(source.Read() == null, "lostDuringRead");
                consent = true;
                Check(source.Discover() == null, "noImplicitRegrant");
            }
            using (var ocr = DailyObservation.Open(scope, Grant(main, stop.Token, true, true), DailyChannel.Ocr, null))
            {
                var preview = ocr.Read();
                Check(preview.Channel == DailyChannel.Ocr && main.Reads == 2, "syntheticOcr");
                SystemEvents.Change(SessionSwitchReason.SessionLock);
                SystemEvents.Change(SessionSwitchReason.SessionUnlock);
                Check(preview.Revoked.IsCancellationRequested && ocr.Read() == null, "lock");
            }
            using (var source = DailyObservation.Open(scope, Grant(main, stop.Token), DailyChannel.Uia, decode))
            {
                var preview = source.Read();
                privacy.Cancel();
                Check(preview.Revoked.IsCancellationRequested && source.Read() == null, "privacy");
            }
        }
    }
}
#endif
