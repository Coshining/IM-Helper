#if IMHELPER_APP
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.Replies;

namespace IMHelper.Moments
{
    internal sealed class PrivateSuggestion : IDisposable
    {
        readonly DesktopScope scope;
        readonly WeakReference<DesktopTurn> observed;
        readonly DesktopTurn original, request;
        readonly Post source;
        readonly Book book;
        readonly CancellationTokenSource lifetime;
        readonly CancellationToken stopped;
        bool started, consumed;

        static bool Eligible(DesktopScope scope, DesktopTurn turn, Book book, Post post)
        {
            return turn != null && scope == turn.Scope && !scope.Group && !scope.Synthetic &&
                !String.IsNullOrWhiteSpace(scope.Account) && !String.IsNullOrWhiteSpace(scope.Contact) &&
                scope.Stop.CanBeCanceled && turn.Stop.CanBeCanceled && turn.Identity != null &&
                turn.Identity.Plugin == "weixin" && !turn.Identity.Group && turn.Verified &&
                book.Rules.Enabled && post != null && book.Posts.Contains(post) && post.Verified && !post.Ignored &&
                !String.IsNullOrWhiteSpace(post.Body) && !String.IsNullOrWhiteSpace(post.Author) &&
                post.First > DateTime.Now.AddDays(-7) && post.First <= DateTime.Now;
        }

        internal static PrivateSuggestion Confirm(DesktopScope scope, WeakReference<DesktopTurn> observed,
            Book book, Post post, bool confirmed)
        {
            DesktopTurn turn;
            if (!confirmed || !observed.TryGetTarget(out turn) || !Eligible(scope, turn, book, post)) return null;
            return new PrivateSuggestion(scope, observed, turn, book, post);
        }

        PrivateSuggestion(DesktopScope scope, WeakReference<DesktopTurn> observed, DesktopTurn turn, Book book, Post post)
        {
            this.scope = scope; this.observed = observed; original = turn;
            this.book = book; source = post;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop, turn.Stop, turn.Identity.Revoked,
                scope.PrivacyToken(turn.Identity.Plugin));
            stopped = lifetime.Token;
            var remaining = post.First.AddDays(7) - DateTime.Now;
            lifetime.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
            request = new DesktopTurn(scope, turn.Window, turn.Generation, turn.View, stopped, turn.Baseline)
                { Identity = turn.Identity };
        }

        internal CancellationToken Stop { get { return stopped; } }
        internal VerifiedIdentity Owner { get { return request.Identity; } }
        internal bool Started { get { return started; } }

        internal bool Valid(Book currentBook, Post selected)
        {
            DesktopTurn turn;
            return !stopped.IsCancellationRequested && currentBook == book && selected == source &&
                observed.TryGetTarget(out turn) && turn == original && turn.Identity == request.Identity &&
                Eligible(scope, turn, book, source) && !stopped.IsCancellationRequested;
        }

        void Supply(DesktopTurn turn, ReplyContext context)
        {
            if (turn != request || consumed || !Valid(book, source)) throw new OperationCanceledException();
            consumed = true;
            context.PrivateTerms = new[] { source.Author };
            context.Evidence = new[] { new ReplyEvidence("本人核实的朋友圈", "本次", "所选动态",
                "对方公开动态（仅作本次私聊背景，并非来信）：" + source.Body) };
        }

        internal static IDesktopReplies Replies(Action<DesktopTurn, ReplyContext> supply)
        {
            return new DesktopReplies(supply, account => new CloudReplyService(DesktopReplies.OpenStore(account)),
                ReplyConsent.AskAsync);
        }

        internal async Task<Suggestions> Generate(IWin32Window owner,
            Func<Action<DesktopTurn, ReplyContext>, IDesktopReplies> create)
        {
            if (started || !Valid(book, source)) return null;
            started = true;
            var result = await create(Supply).GenerateAsync(request, "自然、简短，不主动推销", owner);
            if (!Valid(book, source) || result == null || !consumed && !String.IsNullOrEmpty(result.First)) return null;
            return result;
        }

        internal void Cancel()
        {
            if (!stopped.IsCancellationRequested) lifetime.Cancel();
        }

        public void Dispose() { Cancel(); lifetime.Dispose(); }
    }
}
#endif
