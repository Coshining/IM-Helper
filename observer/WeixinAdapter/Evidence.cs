#if IMHELPER_APP
using System;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.Decisions;

namespace IMHelper.WeixinDevice
{
    internal enum Mark { Unknown, Plain, Member, All, Quote, Forward, List }

    internal sealed class Message
    {
        internal readonly string Sender, Body, Recipient, Quote;
        internal readonly long Position;
        internal readonly Mark Mark;

        internal Message(long position, string sender, string body, Mark mark, string recipient = null, string quote = null)
        {
            Position = position; Sender = sender; Body = body; Mark = mark; Recipient = recipient; Quote = quote;
        }

        internal Mention Classify(string account)
        {
            if (Mark == Mark.Quote || !String.IsNullOrEmpty(Quote)) return Mention.Quoted;
            if (Mark == Mark.Forward) return Mention.Forwarded;
            if (Mark == Mark.List) return Mention.ListOnly;
            if (Mark == Mark.All) return Mention.Everyone;
            if (Mark == Mark.Member && !String.IsNullOrWhiteSpace(Recipient))
                return Recipient == account && Sender != account && Position > 0 ? Mention.DirectVerified : Mention.Other;
            return Body.Contains("@") ? Mention.TypedName : Mention.None;
        }

        internal bool Same(Message other)
        {
            return Position == other.Position && Sender == other.Sender && Body == other.Body &&
                Recipient == other.Recipient && Mark == other.Mark && Quote == other.Quote;
        }
    }

    internal sealed class Reading
    {
        internal Stamp Target { get; set; }
        internal IntPtr Window { get; set; }
        internal long ProcessStart { get; set; }
        internal string InputId { get; set; }
        internal Message[] Rows { get; set; }
        internal string Unresolved { get; set; }
        internal DateTime Received { get; set; }
        internal bool Continuous { get; set; }
        internal bool Unanswered { get; set; }
        internal bool PublicOnly { get; set; }
        internal bool WriteAllowed { get; set; }
        internal bool AutoAllowed { get; set; }
        internal bool GroupVerified { get; set; }
        internal bool AbsolutePositionVerified { get; set; }
        internal long Tail { get { return Rows.Last().Position; } }
        internal long SourcePosition { get { return AbsolutePositionVerified ? Tail : 0; } }

        internal bool Valid(DesktopScope scope)
        {
            if (scope.Synthetic || !scope.Stop.CanBeCanceled || scope.Stop.IsCancellationRequested ||
                Target == null || Target.Account != scope.Account || Target.Chat != scope.Contact ||
                Target.Group != scope.Group || Window == IntPtr.Zero || ProcessStart <= 0 ||
                Rows == null || Rows.Length == 0 || Received.Kind != DateTimeKind.Utc || Received > DateTime.UtcNow ||
                (scope.Group && String.IsNullOrWhiteSpace(Target.Speaker))) return false;
            long last = 0;
            foreach (var row in Rows)
            {
                if (row == null || row.Position <= last || String.IsNullOrWhiteSpace(row.Body) ||
                    String.IsNullOrWhiteSpace(row.Sender) || row.Sender == Target.Account ||
                    row.Sender != (scope.Group ? Target.Speaker : Target.Chat) || row.Mark == Mark.List) return false;
                last = row.Position;
            }
            return true;
        }

        internal bool Same(Reading next)
        {
            return next != null && Target.Matches(next.Target) && Window == next.Window &&
                AbsolutePositionVerified == next.AbsolutePositionVerified &&
                ProcessStart == next.ProcessStart && InputId == next.InputId && Unresolved == next.Unresolved &&
                Unanswered == next.Unanswered && Continuous == next.Continuous && WriteAllowed == next.WriteAllowed &&
                AutoAllowed == next.AutoAllowed && GroupVerified == next.GroupVerified && PublicOnly == next.PublicOnly &&
                next.Rows != null && Rows.Length == next.Rows.Length && Rows.Zip(next.Rows, (left, right) =>
                    right != null && left.Same(right)).All(match => match);
        }

        internal WriteContext Context(bool baseline)
        {
            var last = Rows.Last();
            var mention = last.Classify(Target.Account);
            bool direct = GroupVerified && mention == Mention.DirectVerified &&
                Rows.Take(Rows.Length - 1).All(row => row.Mark == Mark.Plain && row.Quote == null);
            if (!direct && mention == Mention.DirectVerified) mention = Mention.None;
            string body = String.Join("\n", Rows.Select(row => row.Body));
            Topic topic = body == "你好" || body == "您好" ? Topic.Greeting : body == "谢谢" ? Topic.Thanks : Topic.None;
            bool writable = WriteAllowed && SourcePosition > 0;
            return new WriteContext {
                Target = Target, IdentityVerified = true, Authorized = writable, W3 = writable,
                W4 = writable && Continuous && AutoAllowed, W7 = GroupVerified,
                DetectsIntervention = AutoAllowed, Continuous = Continuous,
                Round = new Incoming { WholeRound = body, Quotes = String.Join("\n", Rows.Select(row => row.Quote)),
                    Unresolved = Unresolved, AlreadyAnswered = !Unanswered, ReceivedUtc = Received,
                    PublicGroupSourcesOnly = PublicOnly, Mention = mention, Topic = topic,
                    Semantic = topic == Topic.None ? Risk.Unrated : Risk.Routine,
                    Origin = baseline || !Continuous || SourcePosition == 0 ? Origin.Baseline : Origin.Live }
            };
        }
    }

    internal sealed class VerifiedChat : IDesktopObserver
    {
        internal const string Plugin = "weixin";
        private readonly DesktopScope scope;
        private readonly Func<Reading> read;
        private Reading active;
        private ObservedChat current;
        private CancellationTokenSource revoked;
        private volatile bool closed;
        internal VerifiedIdentity CachedIdentity { get { var frame = current; return frame == null ? null : frame.Identity; } }
        private int generation;

        internal VerifiedChat(DesktopScope scope, Func<Reading> read) { this.scope = scope; this.read = read; }

        private Reading Read()
        {
            if (closed || scope.Synthetic || !scope.CanAccess(Plugin)) return null;
            var next = read();
            return !closed && next != null && next.Valid(scope) && scope.CanAccess(Plugin) ? next : null;
        }

        private void Reset()
        {
            var token = revoked;
            active = null; current = null; revoked = null;
            if (token != null) { token.Cancel(); token.Dispose(); }
        }

        public ObservedChat Current
        {
            get
            {
                var next = Read();
                if (next == null) { Reset(); return null; }
                if (active != null && active.Same(next)) return current;
                var stamp = next.Target;
                bool baseline = active == null || !next.Continuous || next.SourcePosition == 0 || active.SourcePosition == 0 || active.Window != next.Window ||
                    active.ProcessStart != next.ProcessStart || !stamp.SameScope(active.Target) ||
                    stamp.Round <= active.Target.Round || stamp.Context <= active.Target.Context || next.Tail <= active.Tail;
                Reset();
                active = next;
                revoked = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop, scope.PrivacyToken(Plugin));
                ObservedChat bound = null;
                var proof = new VerifiedIdentity(Plugin, stamp.Account, stamp.Chat, stamp.Group, stamp.Speaker,
                    stamp.Binding, stamp.Round, stamp.Context, revoked.Token, () => Recheck(bound), next.SourcePosition);
                var view = new global::Snapshot(stamp.Chat, next.Rows.Select(row => new Bubble(false, row.Body)).ToArray());
                return current = bound = new ObservedChat(view, next.Window, ++generation, baseline, proof);
            }
        }

        public bool Recheck(ObservedChat chat)
        {
            if (chat == null || current != chat) return false;
            if (active.Same(Read())) return true;
            Reset();
            return false;
        }

        internal Reading Match(DesktopTurn turn)
        {
            if (current == null || turn == null || turn.Scope != scope || turn.Identity != current.Identity ||
                turn.Generation != current.Generation || turn.Window != current.Window || turn.View != current.View ||
                turn.Baseline != current.Baseline || !turn.Verified) return null;
            return active;
        }

        public void Dispose() { closed = true; Reset(); }
    }
}
#endif
