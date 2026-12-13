using System;
using System.Threading;
using IMHelper.App;
using IMHelper.WeixinDevice;

internal static partial class Checks
{
    private static void Restricted()
    {
        int passed = 0, identity = 0, role = 0, other = 0, downstream = 0;
        foreach (string fault in new[] { "ok", "missing", "lost", "returned", "reuse", "cancel", "invalid",
            "other", "role", "account", "contact", "mid", "noLease", "noProof", "zero", "generation" })
        using (var stop = new CancellationTokenSource())
        using (var loss = new CancellationTokenSource())
        {
            var original = new IntPtr(123);
            int checks = 0;
            bool live = fault != "lost" && fault != "reuse";
            var proof = new WindowProof(original, 31, 32, 33, fault == "generation" ? 0 : 34, loss.Token,
                () => { checks++; return live; });
            var handle = fault == "other" ? new IntPtr(456) : fault == "zero" ? IntPtr.Zero : original;
            var scope = new DesktopScope("acct", "文件传输助手", false, false, stop.Token, handle,
                fault == "noProof" ? null : proof);
            if (fault == "cancel") stop.Cancel();
            if (fault == "returned") loss.Cancel();
            var profile = new Profile {
                AssistantRole = candidate => { role++; if (candidate != proof) other++; return fault != "role"; },
                Account = candidate => { identity++; if (candidate != proof) other++; if (fault == "mid") loss.Cancel();
                    return fault == "account" ? "other" : scope.Account; },
                Contact = candidate => { identity++; if (candidate != proof) other++; return fault == "contact" ? "other" : scope.Contact; },
                DailyConsent = daily => { downstream++; return true; },
                DailyTarget = daily => { downstream++; return null; },
                Round = (root, list) => { downstream++; return null; },
                Direction = row => { downstream++; return null; },
                Unread = row => { downstream++; return null; }
            };
            if (fault == "missing") profile.Account = null;
            if (fault == "invalid") live = false;
            var preflight = new Preflight(profile);
            int priorRole = role, priorIdentity = identity;
            bool ok = preflight.Check(scope, () => fault != "noLease").StartsWith("仅核实");
            Check(ok == (fault == "ok"), fault);
            int expected = fault == "ok" || fault == "contact" ? 2 : fault == "account" || fault == "mid" ? 1 : 0;
            Check(role - priorRole == (expected > 0 || fault == "role" ? 1 : 0) && identity - priorIdentity == expected,
                "access order");
            if (fault == "other" || fault == "zero" || fault == "noProof" || fault == "returned" || fault == "cancel")
                Check(checks == 0, "unbound");
            live = true;
            if (ok) loss.Cancel();
            var driver = new WriteDriver(preflight.Connect);
            using (var session = driver.Bind(scope))
                Check(session.Current == null && session.Current == null && !preflight.Check(scope, () => true).StartsWith("仅核实")
                    && identity - priorIdentity == expected, "no resurrection");
            var source = new ListDevice();
            var inbox = new Inbox(scope, new DesktopGate(() => { downstream++; return 0; }), source);
            inbox.Configure(true, true, new string[0], new[] { "group" });
            inbox.Scan();
            Check(source.Scans == 0 && source.Opens == 0 && downstream == 0 && other == 0, "restricted");
            passed++;
        }
        Console.WriteLine("restricted cases={0} role={1} identity={2} otherProof={3} downstream={4}",
            passed, role, identity, other, downstream);
    }
}
