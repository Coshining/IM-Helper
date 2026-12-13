#if IMHELPER_APP
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.App;
using IMHelper.Memory;

namespace IMHelper.Extensions
{
    internal sealed class ReadOnlyTurns : IDesktopActions, IDecisionFeed
    {
        private readonly ConditionalWeakTable<VerifiedIdentity, VerifiedChatTitle> titles =
            new ConditionalWeakTable<VerifiedIdentity, VerifiedChatTitle>();
        private readonly IDesktopActions next;
        private const string Refusal = "此来源仅授权只读建议，不支持操作或托管。";

        internal ReadOnlyTurns(IDesktopActions next) { this.next = next; }

        internal VerifiedIdentity Issue(string plugin, VerifiedFrame frame, long generation, CancellationToken revoked,
            Func<bool> recheck)
        {
            var identity = new VerifiedIdentity(plugin, frame.Chat.account, frame.Chat.conversation, frame.Chat.group,
                frame.Speaker, generation, frame.Position, frame.Position, revoked, recheck, frame.Position);
            titles.Add(identity, new VerifiedChatTitle(identity, frame.Chat.title));
            return identity;
        }

        internal VerifiedChatTitle Resolve(DesktopTurn turn, Func<DesktopTurn, VerifiedChatTitle> fallback)
        {
            VerifiedChatTitle title;
            if (turn != null && turn.Identity != null && titles.TryGetValue(turn.Identity, out title))
                return turn.Verified && turn.View.Title == title.Value ? title : null;
            return fallback == null ? null : fallback(turn);
        }

        private bool Blocked(DesktopTurn turn)
        {
            VerifiedChatTitle title;
            return turn != null && turn.Identity != null && titles.TryGetValue(turn.Identity, out title);
        }

        public string BlockReason(DesktopTurn turn, DesktopAction action)
        { return Blocked(turn) ? Refusal : next.BlockReason(turn, action); }

        public Task<string> ExecuteAsync(DesktopTurn turn, DesktopAction action, string body, Func<bool> recheck)
        { return Blocked(turn) ? Task.FromResult(Refusal) : next.ExecuteAsync(turn, action, body, recheck); }

        public void Incoming(DesktopTurn turn, Func<bool> recheck, Action<string> status)
        {
            var feed = next as IDecisionFeed;
            if (!Blocked(turn) && feed != null) feed.Incoming(turn, recheck, status);
        }

        public void Invalidate(DesktopTurn turn) { if (!Blocked(turn)) next.Invalidate(turn); }
        public void Pause() { next.Pause(); }
        public int Pending { get { return next.Pending; } }
        public int Managed { get { return next.Managed; } }
    }
}
#endif
