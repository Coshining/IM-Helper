using System;

namespace IMHelper.Decisions
{
    public interface IClock { DateTime UtcNow { get; } }
    public sealed class SystemClock : IClock { public DateTime UtcNow { get { return DateTime.UtcNow; } } }

    public enum Stage { Drafting, Preview, Countdown, Confirmed, Submitting, Echoed, Failed, Unknown, Cancelled, Handled }
    public enum Authority { None, Confirm, PersonalApproval, Managed }
    public enum Pause { Global, Locked, Logout, Offline, PluginError, Authorization, Budget, Exit }
    public enum Intervention { Switch, Revoked, PolicyChanged, Typing, Takeover, Replied, ObservationLost }
    public enum Choice { Defer, RejectAndTakeOver, AlreadyHandled }
    public enum EchoKind { Inconclusive, NewSelfBubble, FailureMarker }

    [Serializable]
    public sealed class Stamp
    {
        public readonly string Account, Chat, Speaker;
        public readonly bool Group;
        public readonly long Round, Context, Binding, PolicyVersion, Authorization;

        public Stamp(string account, string chat, long round, long context, long binding, long policyVersion,
            long authorization, bool group = false, string speaker = null)
        {
            if (String.IsNullOrWhiteSpace(account) || String.IsNullOrWhiteSpace(chat) || round <= 0 || context <= 0 ||
                binding <= 0 || policyVersion <= 0 || authorization <= 0) throw new ArgumentException("无效版本或身份");
            Account = account; Chat = chat; Round = round; Context = context; Binding = binding;
            PolicyVersion = policyVersion; Authorization = authorization; Group = group; Speaker = speaker;
        }

        internal bool SameScope(Stamp other)
        {
            return other != null && Account == other.Account && Chat == other.Chat && Group == other.Group &&
                PolicyVersion == other.PolicyVersion && Authorization == other.Authorization && Binding == other.Binding;
        }

        internal bool Matches(Stamp other)
        {
            return SameScope(other) && Round == other.Round && Context == other.Context && Speaker == other.Speaker;
        }
    }

    public sealed class Grant
    {
        public Topic Allowed;
        public DateTime WindowStartUtc, WindowEndUtc;
        public TimeSpan Duration = TimeSpan.FromMinutes(30);
        public bool ExplicitSelection, GroupVisibilityAccepted, CanDetectIntervention, ContinuousObservation;
    }

    public sealed class Preview
    {
        public readonly Stamp Target;
        public readonly string Body, Digest;
        public readonly Assessment Review;
        public readonly DateTime ExpiresUtc;
        internal Preview(Stamp target, string body, Assessment review, DateTime expires)
        {
            Target = target; Body = body; Review = review; ExpiresUtc = expires;
            Digest = Vault.Hash(body ?? String.Empty);
        }
    }

    public sealed class Verification
    {
        public Stamp Target;
        public bool IdentityKnown, Authorized, TargetBound, LatestRound, EmptyInputBeforeFill,
            NoComposition, NoDialog, FocusVerified, MethodVerified, NoIntervention, DesktopExclusive,
            SpeakerVerified, DirectMentionVerified, PublicSourcesVerified, StillUnanswered;
        public string ExactReadback;
        public long TailPosition;
        public bool BackgroundActivation, BackgroundAllowed;
        public TimeSpan Idle;
        internal Verification Copy() { return (Verification)MemberwiseClone(); }
    }

    public sealed class Echo
    {
        public Stamp Target;
        public Guid Operation;
        public long Position;
        public EchoKind Kind;
        public string Body;
        public bool FromSelf;
    }

    [Serializable]
    public sealed class Operation
    {
        public long SourcePosition { get; internal set; }
        public Guid Id { get; internal set; }
        public Stamp Target { get; internal set; }
        public Authority Source { get; internal set; }
        public string Digest { get; internal set; }
        public DateTime ApprovedUtc { get; internal set; }
        public DateTime ExpiresUtc { get; internal set; }
        public DateTime StartedUtc { get; internal set; }
        public DateTime FinishedUtc { get; internal set; }
        public long TailPosition { get; internal set; }
        public Stage Status { get; internal set; }
        public bool VerifiedNotSent { get; internal set; }
        internal Operation Copy() { return (Operation)MemberwiseClone(); }
    }

    [Serializable]
    public sealed class Pending
    {
        [System.Runtime.Serialization.OptionalField]
        internal string OwnerPlugin;
        [System.Runtime.Serialization.OptionalField]
        internal bool OwnerSynthetic;
        public long SourcePosition { get; internal set; }
        public Guid Id { get; internal set; }
        public Stamp Target { get; internal set; }
        public string Matter { get; internal set; }
        public string Trigger { get; internal set; }
        public string Reason { get; internal set; }
        public string Evidence { get; internal set; }
        public string Missing { get; internal set; }
        public string Suggested { get; internal set; }
        public string Commitment { get; internal set; }
        public DateTime CreatedUtc { get; internal set; }
        public DateTime UpdatedUtc { get; internal set; }
        public long InitialRound { get; internal set; }
        public long PreviousRound { get; internal set; }
        public string Question { get; internal set; }
        public string SourceId { get; internal set; }
        public string InitialTrigger { get; internal set; }
        public string ApprovalScope { get { return "仅限当前对象、本轮和预览终稿一次；新消息或预览满 10 分钟即失效"; } }
        public bool Reminded { get; internal set; }
        public long Revision { get; internal set; }
        internal Pending Copy() { return (Pending)MemberwiseClone(); }
    }

    public sealed class Notice
    {
        public readonly Guid Item;
        public readonly bool Reminder;
        public string Text { get { return "有一项决策需要你确认"; } }
        internal Notice(Guid item, bool reminder) { Item = item; Reminder = reminder; }
    }

    public sealed class Snapshot
    {
        public Stage Status { get; internal set; }
        public Stamp Target { get; internal set; }
        public Preview Preview { get; internal set; }
        public string Reason { get; internal set; }
        public DateTime ManagedUntilUtc { get; internal set; }
        public DateTime DueUtc { get; internal set; }
        public Guid Intent { get; internal set; }
    }
}
