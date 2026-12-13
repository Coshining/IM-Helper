using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IMHelper.Memory;
using IMHelper.WeixinDevice;

internal static class Audit
{
    internal static void Write(string message)
    {
#if TITLE
        if (message.StartsWith("memory_title_rejected reason=", StringComparison.Ordinal)) return;
#endif
        throw new InvalidOperationException(message);
    }
}

namespace IMHelper.App
{
    internal sealed partial class HostRounds
    {
        private static int memoryPass, memoryFail;
        private readonly List<MergeResult> merges = new List<MergeResult>();
        private DesktopScope memoryScope;
        private MemoryBridge bridge;
#if TITLE
        private const string ArchiveTitle = "QA display";
#else
        private string ArchiveTitle { get { return memoryScope.Contact; } }
#endif

        private void ConnectMemory(DesktopScope scope)
        {
            memoryScope = scope;
            bridge = new MemoryBridge(Path.Combine(Trace.Root, "memory"));
            using (var archive = Archive(true)) archive.Service.Consent(archive.Chat, true, false);
#if TITLE
            WireTitles();
#else
            bridge.Merged += (turn, result) => merges.Add(result);
            modules.Observed += bridge.Observe;
#endif
        }

        private DesktopArchive Archive(bool create)
        {
            return new DesktopArchive(bridge.Root, memoryScope, VerifiedChat.Plugin, ArchiveTitle, create);
        }

        private HistoryView Read()
        {
            using (var archive = Archive(false)) return archive.Service.ReadHistory(archive.Chat);
        }

        private static void CheckResult(string name, bool ok, string detail)
        {
            if (ok) memoryPass++; else memoryFail++;
            Console.WriteLine("{0} memory.{1} {2}", ok ? "PASS" : "FAIL", name, detail);
        }

        private void CheckMemory(string name, int rows, int incoming)
        {
            var history = Read();
            var ids = merges.SelectMany(result => result.NewIncoming).ToArray();
            var positions = history.Messages.Select(row => row.SourcePosition);
            bool ok = !history.HasGap && history.Messages.Length == rows && merges.Count == rows &&
                merges.All(result => result.Added == 1) && ids.Length == incoming &&
                ids.SequenceEqual(history.Messages.Skip(1).Select(row => row.Id)) &&
                positions.SequenceEqual(Enumerable.Range(10, rows).Select(position => (long)position));
            CheckResult(name, ok, "rows=" + history.Messages.Length + " merges=" + merges.Count + " incoming=" + ids.Length);
        }

        private void CheckRestored(string name, int expected)
        {
            var history = Read();
            var tail = history.Messages.LastOrDefault();
            bool ok = merges.Count == expected && merges.Take(expected - 1).All(item => item.NewIncoming.Length == 0) &&
                merges.Last().Added == 1 && merges.Last().NewIncoming.Length == 1 && tail != null &&
                tail.SourcePosition == 13 && tail.Id == merges.Last().NewIncoming[0] && Trace.AcceptedLive == 1;
            CheckResult(name, ok, "rows=" + history.Messages.Length + " added=" + String.Join(",", merges.Select(item => item.Added)) +
                " incoming=" + String.Join(",", merges.Select(item => item.NewIncoming.Length)) +
                " tail=" + (tail == null ? -1 : tail.SourcePosition) + " acceptedLive=" + Trace.AcceptedLive);
        }

        private void RestoreSingle()
        {
            for (int position = 10; position <= 13; position++)
            {
                main = Frame(11, position, position, position >= 12);
                left.Poll();
            }
            CheckRestored("restoreSingle", 4);
        }

        private void Restart()
        {
            Both(10, true, false, false);
            Both(11, true, false, true);
            CheckMemory("transfer", 2, 1);
            var prior = Read();
            var reopened = new MemoryBridge(bridge.Root);
#if TITLE
            reopened.ResolveTitle = CurrentTitle;
#endif
            var results = new List<MergeResult>();
            reopened.Merged += (turn, result) => results.Add(result);
            using (var reader = new VerifiedChat(memoryScope, () => main))
            {
                foreach (int position in new[] { 11, 12 })
                {
                    main = Frame(11, position, position, true);
                    var view = reader.Current;
                    var turn = new DesktopTurn(memoryScope, view.Window, view.Generation, view.View, stop.Token, view.Baseline)
                        { Identity = view.Identity };
                    reopened.Observe(turn);
                }
            }
            var history = Read();
            CheckResult("reopen", results.Count == 2 && results[0].Added == 0 && results[0].NewIncoming.Length == 0 &&
                prior.Revision == results[0].Revision && results[1].Added == 1 && results[1].NewIncoming.Length == 1 &&
                history.Messages.Length == 3 && history.Messages.Last().Id == results[1].NewIncoming[0],
                "rows=" + history.Messages.Length + " added=" + String.Join(",", results.Select(item => item.Added)) +
                " incoming=" + String.Join(",", results.Select(item => item.NewIncoming.Length)));
        }
    }
}
