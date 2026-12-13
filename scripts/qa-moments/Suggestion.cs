using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.Moments;
using IMHelper.Replies;

namespace System.Windows.Forms
{
    internal interface IWin32Window { }
    internal class Control { }
}

namespace IMHelper.Replies
{
    internal sealed class ReplyContext
    {
        internal string[] PrivateTerms;
        internal ReplyEvidence[] Evidence;
    }

    internal sealed class ReplyEvidence
    {
        internal readonly string Quote;
        internal ReplyEvidence(string name, string version, string location, string quote) { Quote = quote; }
    }

    internal sealed class CloudReplyService
    {
        internal CloudReplyService(object store) { throw new InvalidOperationException(); }
    }

    internal static class ReplyConsent
    {
        internal static void AskAsync() { throw new InvalidOperationException(); }
    }

    internal sealed class DesktopReplies : IDesktopReplies
    {
        internal DesktopReplies(Action<DesktopTurn, ReplyContext> supply, Func<string, CloudReplyService> open,
            Action consent) { throw new InvalidOperationException(); }
        internal static object OpenStore(string account) { throw new InvalidOperationException(); }
        public Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner)
        { throw new InvalidOperationException(); }
    }
}

public static partial class Replay
{
    sealed class Capture : IDesktopReplies
    {
        internal readonly ReplyContext Context = new ReplyContext();
        internal DesktopTurn Target;
        internal int Calls;
        internal bool DoubleRejected;
        internal Action BeforeReturn = delegate { };
        Action<DesktopTurn, ReplyContext> supply;

        internal IDesktopReplies Create(Action<DesktopTurn, ReplyContext> fill) { supply = fill; return this; }

        public Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner)
        {
            Target = turn; Calls++;
            supply(turn, Context);
            try { supply(turn, new ReplyContext()); }
            catch (OperationCanceledException) { DoubleRejected = true; }
            BeforeReturn();
            return Task.FromResult(new Suggestions("仅草稿", "", "", ""));
        }
    }

    static DesktopTurn Turn(DesktopScope scope, CancellationToken revoked, string contact = null)
    {
        return new DesktopTurn(scope, IntPtr.Zero, 1, new Snapshot(scope.Contact, new Bubble(false, "私聊哨兵")),
            scope.Stop, false) { Identity = new VerifiedIdentity("weixin", scope.Account, contact ?? scope.Contact,
                scope.Group, null, 1, 1, 1, revoked, () => true) };
    }

    static void Suggestion()
    {
        var now = DateTime.Now.AddMinutes(-1);
        var book = Start(now.AddMinutes(-1));
        Scan(book, now, Item("first"), Item("other", "另一条"), Base);
        var source = book.Posts.First();
        bool rejected = false;
        try { Cell.Parse(Noon, "某人 新店 刚刚", " ", ""); }
        catch (FormatException) { rejected = true; }
        Check("T17.noAuthor", rejected);
        using (var life = new CancellationTokenSource())
        using (var revoke = new CancellationTokenSource())
        {
            var scope = new DesktopScope("A", "甲", false, false, life.Token);
            var original = Turn(scope, revoke.Token);
            var observed = new WeakReference<DesktopTurn>(original);
            Func<PrivateSuggestion> confirm = () => PrivateSuggestion.Confirm(scope, observed, book, source, true);
            using (var no = PrivateSuggestion.Confirm(scope, observed, book, source, false))
                Check("T17.unconfirmed", no == null);
            var group = new DesktopScope("A", "甲", true, false, life.Token);
            var groupTurn = Turn(group, revoke.Token);
            observed.SetTarget(groupTurn);
            using (var no = PrivateSuggestion.Confirm(group, observed, book, source, true))
                Check("T17.group", no == null);
            var wrong = Turn(scope, revoke.Token, "乙");
            observed.SetTarget(wrong);
            using (var no = confirm()) Check("T17.wrongTarget", no == null);
            observed.SetTarget(original);
            source.Verified = false;
            using (var no = confirm()) Check("T17.incomplete", no == null);
            source.Verified = true;
            using (var grant = confirm())
            {
                var sink = new Capture();
                var draft = grant.Generate(null, sink.Create).Result;
                Check("T17.once", draft != null && draft.First == "仅草稿" && sink.Target.Scope == scope &&
                    sink.Target.Identity == original.Identity && sink.DoubleRejected &&
                    grant.Generate(null, sink.Create).Result == null && sink.Calls == 1);
                Check("T17.evidence", sink.Context.PrivateTerms.SequenceEqual(new[] { "甲" }) &&
                    sink.Context.Evidence.Length == 1 && sink.Context.Evidence[0].Quote.EndsWith(source.Body) &&
                    !sink.Context.Evidence[0].Quote.Contains("私聊哨兵") && !sink.Context.Evidence[0].Quote.Contains("另一条"));
                Check("T17.reselect", !grant.Valid(book, book.Posts.Last()));
            }
            using (var grant = confirm())
            {
                var sink = new Capture { BeforeReturn = () => observed.SetTarget(wrong) };
                Check("T17.switch", grant.Generate(null, sink.Create).Result == null && sink.Calls == 1);
            }
            observed.SetTarget(original);
            var other = Start(now.AddMinutes(-1), account: "B");
            Scan(other, now, Item("foreign"), Base);
            using (var mismatch = PrivateSuggestion.Confirm(scope, observed, other, other.Posts.First(), true))
                Check("T17.foreignBook", mismatch == null, "componentOnly accepted=" + (mismatch != null));
            using (var grant = confirm())
            {
                revoke.Cancel();
                Check("T17.revoked", grant.Stop.IsCancellationRequested && !grant.Valid(book, source));
            }
            GC.KeepAlive(original); GC.KeepAlive(groupTurn); GC.KeepAlive(wrong);
        }
    }
}
