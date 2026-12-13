using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.Decisions;
using IMHelper.Memory;
using IMHelper.WeixinDevice;
using Row = IMHelper.WeixinDevice.Message;

namespace IMHelper.App { internal sealed class DesktopGate { } }
namespace IMHelper.Replies { internal sealed class ReplyContext { internal string Profile { get; set; } } }
internal static class Audit { internal static void Write(string message) { throw new InvalidOperationException(message); } }

internal static class RoundChecks
{
    private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly List<MergeResult> Merges = new List<MergeResult>();
    private static readonly List<DesktopTurn> Events = new List<DesktopTurn>();
    private static int passed, failed;
    internal static void Record(MergeResult result) { Merges.Add(result); }

    private static void Check(string id, bool ok, string evidence)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine("{0} {1} {2}", ok ? "PASS" : "FAIL", id, evidence);
    }

    private static DesktopModules Start(string path)
    {
        Events.Clear();
        Merges.Clear();
        var modules = new DesktopModules();
        modules.Observed += new MemoryBridge(path).Observe;
        modules.Observed += Events.Add;
        return modules;
    }

    private static Reading Frame(string contact, int handle, int round, int tail, string body)
    {
        var anchor = new Row(1, contact, "seed", Mark.Plain);
        return new Reading {
            Target = new Stamp("account", contact, round, round, handle, 1, 1),
            Window = new IntPtr(handle), ProcessStart = 901, Continuous = true, Unanswered = true,
            Received = DateTime.UtcNow.AddSeconds(-1), Rows = tail == 1 ? new[] { anchor } :
                new[] { anchor, new Row(tail, contact, body, Mark.Plain) }
        };
    }

    private static DesktopScope Scope(string contact, CancellationToken token)
    {
        return new DesktopScope("account", contact, false, false, token);
    }

    private static void Allow(string path, DesktopScope scope, string title)
    {
        using (var archive = new DesktopArchive(path, scope, VerifiedChat.Plugin, title, true))
            archive.Service.Consent(archive.Chat, true, false);
    }

    private static HistoryView Read(string path, DesktopScope scope)
    {
        using (var archive = new DesktopArchive(path, scope, VerifiedChat.Plugin, null, false))
            return archive.Service.ReadHistory(archive.Chat);
    }

    private static DesktopTurn Publish(DesktopModules modules, DesktopScope scope, ObservedChat chat)
    {
        var turn = new DesktopTurn(scope, chat.Window, chat.Generation, chat.View, scope.Stop, chat.Baseline)
            { Identity = chat.Identity };
        if (!turn.Verified) throw new InvalidOperationException("fixture not verified");
        modules.Publish(turn);
        return turn;
    }

    private static void Switch(CancellationToken token)
    {
        var path = Path.Combine(Root, "switch");
        var modules = Start(path);
        var first = Scope("id-A", token);
        var second = Scope("id-B", token);
        Allow(path, first, first.Contact);
        Allow(path, second, second.Contact);
        var frame = Frame(first.Contact, 11, 1, 2, "private-A");
        using (var old = new VerifiedChat(first, () => frame))
        using (var next = new VerifiedChat(second, () => frame))
        {
            var turn = Publish(modules, first, old.Current);
            frame = Frame(second.Contact, 11, 1, 2, "private-B");
            modules.Publish(turn);
            var current = Publish(modules, second, next.Current);
            var left = Read(path, first).Messages;
            var right = Read(path, second).Messages;
            Check("Verified.switch", turn.Identity.Revoked.IsCancellationRequested && !turn.Verified && current.Verified &&
                Events.Count == 2 && left.Length == 2 && right.Length == 2 && left.Last().Text == "private-A" &&
                right.Last().Text == "private-B", "events=" + Events.Count + " revoked=" + !turn.Verified);
        }
    }

    private static void Namesake(CancellationToken token)
    {
        var path = Path.Combine(Root, "namesake");
        var modules = Start(path);
        var first = Scope("id-A", token);
        var second = Scope("id-B", token);
        Allow(path, first, "same");
        Allow(path, second, "same");
        var frame = Frame(first.Contact, 11, 1, 2, "private-A");
        using (var old = new VerifiedChat(first, () => frame))
        using (var next = new VerifiedChat(second, () => frame))
        {
            var previous = Publish(modules, first, old.Current);
            frame = Frame(second.Contact, 11, 1, 2, "private-B");
            modules.Publish(previous);
            var current = Publish(modules, second, next.Current);
            Check("Verified.aliasTitle", Read(path, first).Messages.Length == 2 && Read(path, second).Messages.Length == 2,
                "events=" + Events.Count + " merges=" + Merges.Count + " titleIsId=" + (current.View.Title == second.Contact));
        }
        Events.Clear();
        using (var revoked = new CancellationTokenSource())
        {
            var view = new Snapshot("same", new Bubble(false, first.Contact));
            var proof = new VerifiedIdentity(VerifiedChat.Plugin, first.Account, first.Contact, false, null,
                1, 1, 1, revoked.Token, () => true);
            var turn = Publish(modules, first, new ObservedChat(view, new IntPtr(11), 1, true, proof));
            revoked.Cancel();
            modules.Publish(turn);
        }
        using (var proofToken = new CancellationTokenSource())
        {
            var proof = new VerifiedIdentity(VerifiedChat.Plugin, second.Account, second.Contact, false, null,
                2, 1, 1, proofToken.Token, () => true);
            var view = new Snapshot("same", new Bubble(false, second.Contact));
            Publish(modules, second, new ObservedChat(view, new IntPtr(11), 2, true, proof));
        }
        var left = Read(path, first).Messages;
        var right = Read(path, second).Messages;
        Check("Desktop.namesake", Events.Count == 2 && left.Length == 1 && left[0].Text == first.Contact &&
            right.Length == 1 && right[0].Text == second.Contact, "events=" + Events.Count + " rows=" + left.Length + "/" + right.Length);
    }

    private static void Dual(CancellationToken token, bool split)
    {
        string name = split ? "split" : "shared";
        var path = Path.Combine(Root, name);
        var modules = Start(path);
        var scope = Scope("peer", token);
        Allow(path, scope, scope.Contact);
        var main = Frame(scope.Contact, 11, 1, 1, null);
        var chat = Frame(scope.Contact, 22, 1, 1, null);
        using (var left = new VerifiedChat(scope, () => main))
        using (var right = new VerifiedChat(scope, () => chat))
        using (var decision = new DecisionEngine(Path.Combine(path, "decision"), scope.Account, new SystemClock()))
        {
            Publish(modules, scope, left.Current);
            Publish(modules, scope, right.Current);
            if (Read(path, scope).Messages.Length != 1) throw new InvalidOperationException("baseline");
            Merges.Clear(); Events.Clear();
            main = Frame(scope.Contact, 11, 2, 2, "incoming");
            chat = Frame(scope.Contact, 22, split ? 3 : 2, 2, "incoming");
            var first = Publish(modules, scope, left.Current);
            var second = Publish(modules, scope, right.Current);
            int accepted = 0;
            foreach (var evidence in new[] { left.Match(first), right.Match(second) })
                if (decision.Observe(evidence.Target, evidence.Context(false).Round)) accepted++;
            int live = Events.Count(turn => !turn.Baseline && turn.Verified);
            int rounds = Events.Select(turn => turn.Identity.Round).Distinct().Count();
            int incoming = Merges.Sum(result => result.NewIncoming.Length);
            var history = Read(path, scope);
            Check(name + ".memory", history.Messages.Length == 2 && !history.HasGap && Merges.Count == 2 &&
                Merges[0].Added == 1 && Merges[1].Added == 0 && Merges[0].Revision == Merges[1].Revision,
                "rows=" + history.Messages.Length + " merges=" + Merges.Count + " added=" + Merges.Sum(result => result.Added));
            Check(name + ".publishOnce", live == 1, "liveEvents=" + live + " roundIds=" + rounds);
            Check(name + ".newIncoming", incoming == 1, "newIncoming=" + incoming);
            Check(name + ".decision", accepted == 1, "observeAccepted=" + accepted);
        }
    }

    private static void PersistentControl()
    {
        using (var service = new MemoryService(Path.Combine(Root, "persistent"), true))
        {
            var scope = new ChatScope("weixin", "account", ChatKind.Direct);
            var left = service.Bind(new WindowRef("qa", "batch", 11), scope, "same", "peer");
            var right = service.Bind(new WindowRef("qa", "batch", 22), scope, "same", "peer");
            var anchor = new Observation(Direction.Peer, "seed");
            var next = new Observation(Direction.Peer, "incoming");
            foreach (var binding in new[] { left, right }) service.Merge(binding, Capture.Baseline, true, anchor);
            var first = service.Merge(left, Capture.Live, true, anchor, next);
            var second = service.Merge(right, Capture.Live, true, anchor, next);
            Check("Memory.persistent", first.NewIncoming.Length == 1 && second.NewIncoming.Length == 0 &&
                first.Revision == second.Revision, "incoming=" + first.NewIncoming.Length + "/" + second.NewIncoming.Length);
        }
    }

    private static int Main()
    {
        try
        {
            using (var source = new CancellationTokenSource())
            {
                Switch(source.Token);
                Namesake(source.Token);
                Dual(source.Token, false);
                Dual(source.Token, true);
                PersistentControl();
            }
            Console.WriteLine("verified pass={0} fail={1}", passed, failed);
            return failed == 0 ? 0 : 2;
        }
        catch (Exception error)
        {
            Console.WriteLine("harness_error type=" + error.GetType().Name + " at=" + error.StackTrace);
            return 1;
        }
    }
}
