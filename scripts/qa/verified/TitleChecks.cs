using System;
using System.Collections.Generic;
using System.Linq;
using IMHelper.Memory;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        internal void ConnectForReplay(MemoryBridge bridge) { WireMemory(bridge); }
    }

    internal sealed partial class HostRounds
    {
        private static int titlePass, titleFail;
        private readonly List<TitleRefusal> rejected = new List<TitleRefusal>();

        private static VerifiedChatTitle CurrentTitle(DesktopTurn turn)
        {
            return new VerifiedChatTitle(turn.Identity, ArchiveTitle);
        }

        private void WireTitles()
        {
            modules.MemoryTitleProvider = CurrentTitle;
            modules.MemoryMerged += (turn, result) => merges.Add(result);
            modules.MemoryTitleRejected += (scope, reason) => rejected.Add(reason);
            modules.ConnectForReplay(bridge);
        }

        private static void TitleCheck(string name, bool ok, string detail)
        {
            if (ok) titlePass++; else titleFail++;
            Console.WriteLine("{0} title.{1} {2}", ok ? "PASS" : "FAIL", name, detail);
        }

        private void CheckOrder(string name, bool verified)
        {
            string[] expected = { "weixin:10:10:10", "weixin:11:111:111", "weixin:12:12:12" };
            var history = Read();
            bool ok = Trace.Published == 3 && Trace.Live == 2 && Trace.Calls == 3 && Trace.Observed == 3 &&
                Trace.Accepted == 3 && Trace.AcceptedLive == 2 && Trace.Order.SequenceEqual(expected);
            if (verified) ok &= rejected.Count == 0 && merges.Count == 3 && history.Messages.Length == 3 &&
                merges.Sum(item => item.NewIncoming.Length) == 2;
            else ok &= rejected.Count == 3 && merges.Count == 0 && history.Messages.Length == 0;
            TitleCheck(name, ok, Trace.Counts() + " order=" + String.Join(",", Trace.Order) + " rows=" +
                history.Messages.Length + " merges=" + merges.Count + " rejected=" + String.Join(",", rejected));
        }

        private void Denied(string name, TitleRefusal reason)
        {
            Both(10, true, true, false);
            Both(11, true, true, true);
            Both(12, true, true, false);
            CheckOrder(name, false);
            TitleCheck(name + ".reason", rejected.SequenceEqual(Enumerable.Repeat(reason, 3)), "expected=" + reason);
        }

        private void StaleTitle()
        {
            VerifiedChatTitle prior = null;
            modules.MemoryTitleProvider = turn => prior ?? (prior = CurrentTitle(turn));
            Both(10, true, true, false);
            var before = Read();
            Both(11, true, true, true);
            var after = Read();
            TitleCheck("stale", rejected.SequenceEqual(new[] { TitleRefusal.MissingProof }) && merges.Count == 1 &&
                after.Revision == before.Revision && after.Messages.Length == 1 && after.Messages[0].SourcePosition == 10 &&
                Trace.AcceptedLive == 1, "rows=" + after.Messages.Length + " rejected=" + String.Join(",", rejected));
        }

        private static bool RunTitles()
        {
            using (var test = new HostRounds("missing"))
            {
                test.modules.MemoryTitleProvider = null;
                test.Denied("absent", TitleRefusal.MissingProof);
            }
            using (var test = new HostRounds("conflict"))
            {
                test.modules.MemoryTitleProvider = turn => new VerifiedChatTitle(turn.Identity, "other display");
                test.Denied("conflict", TitleRefusal.ArchiveConflict);
            }
            using (var test = new HostRounds("stale")) test.StaleTitle();
            Console.WriteLine("titles pass={0} fail={1}", titlePass, titleFail);
            return titleFail == 0;
        }
    }
}
