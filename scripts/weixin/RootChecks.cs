using System;
using System.Threading;
using IMHelper.App;
using IMHelper.WeixinDevice;

internal static partial class Checks
{
    private sealed class SyntheticRoot : IRootProperties
    {
        internal int Visits, RejectAt, CancelAt, ThrowAt, Foreign;
        internal WindowProof Original;
        internal CancellationTokenSource Lost;

        private bool Pass()
        {
            Visits++;
            if (Visits == CancelAt) Lost.Cancel();
            if (Visits == ThrowAt) throw new InvalidOperationException();
            return Visits != RejectAt;
        }

        public bool? Owner(WindowProof proof)
        {
            if (proof != Original) Foreign++;
            return Pass();
        }
        public long Started { get { return Pass() ? 300L : 301L; } }
        public string Executable { get { return Pass() ? "Weixin" : "other"; } }
        public string Version { get { return Pass() ? "4.2.1.11" : "4.2.1.12"; } }
        public bool Attach(IntPtr window)
        {
            if (window != Original.Handle) Foreign++;
            return Pass();
        }
        public int ProcessId { get { return Pass() ? 33 : 34; } }
        public IntPtr Handle { get { return Pass() ? Original.Handle : new IntPtr(99); } }
        public string ClassName { get { return Pass() ? "mmui::ChatSingleWindow" : "mmui::MainWindow"; } }
        public bool? IsWindow { get { return Pass(); } }
    }

    private static void Roots()
    {
        int fixtures = 0;
        foreach (string scenario in new[] { "match", "noProof", "wrong", "cancel", "invalid", "stop", "reject", "lost", "throw" })
        for (int at = 1; at <= (scenario == "reject" || scenario == "lost" || scenario == "throw" ? 9 : 1); at++)
        using (var lost = new CancellationTokenSource())
        using (var stop = new CancellationTokenSource())
        {
            fixtures++;
            var handle = new IntPtr(98);
            var proof = new WindowProof(handle, 33, 44, 300, 23, lost.Token, () => scenario != "invalid");
            var scope = new DesktopScope("acct", "文件传输助手", false, false, stop.Token,
                scenario == "wrong" ? new IntPtr(99) : handle, scenario == "noProof" ? null : proof);
            if (scenario == "cancel") lost.Cancel();
            if (scenario == "stop") stop.Cancel();
            int created = 0, identity = 0;
            var source = new SyntheticRoot { Original = proof, Lost = lost,
                RejectAt = scenario == "reject" ? at : 0, CancelAt = scenario == "lost" ? at : 0,
                ThrowAt = scenario == "throw" ? at : 0 };
            var preflight = new Preflight(new Profile { Account = selected => { identity++; return "acct"; },
                Contact = selected => { identity++; return scope.Contact; }, AssistantRole = selected => true });
            var entry = new RootCheckEntry(preflight, () => { created++; return source; });
            var report = entry.For(scope);
            Check(preflight.Connect(scope) == null && report.Result == RootResult.Unknown && created == 0, "passive");
            using (var observer = entry.Run(scope))
                Check(observer.Current == null && !observer.Recheck(null), "no downstream");
            RootResult expected = scenario == "match" ? RootResult.Match : scenario == "reject" && at != 5 ?
                RootResult.Mismatch : RootResult.Unknown;
            Check(report.Result == expected, "root result");
            int reads = scenario == "match" ? 9 : scenario == "lost" || scenario == "reject" || scenario == "throw" ? at : 0;
            using (entry.Run(scope)) { }
            Check(source.Visits == reads && created == (reads == 0 ? 0 : 1) && source.Foreign == 0 && identity == 0,
                "one-shot access");
        }
        Console.WriteLine("root compatibility synthetic cases={0} foreign=0 identity=0", fixtures);
    }
}
