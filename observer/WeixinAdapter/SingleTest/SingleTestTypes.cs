using System;
using System.Threading;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal enum SingleTestState { Rejected, Prepared, Succeeded, Blocked, Unknown, Cancelled, Failed }
    internal enum IdentitySource { Unknown, IndependentAssistant }
    internal enum Delivery { Unknown, Pending, NewSelfBubble, FailureMarker }

    internal sealed class WindowBinding
    {
        internal readonly IntPtr Handle;
        internal readonly int Pid, ThreadId;
        internal readonly long ProcessStart, Lifetime, FocusGeneration;

        internal WindowBinding(IntPtr handle, int pid, int threadId, long processStart, long lifetime, long focus)
        {
            Handle = handle; Pid = pid; ThreadId = threadId;
            ProcessStart = processStart; Lifetime = lifetime; FocusGeneration = focus;
        }

        internal bool Valid
        {
            get { return Handle != IntPtr.Zero && Pid > 0 && ThreadId > 0 && ProcessStart > 0 &&
                Lifetime > 0 && FocusGeneration > 0; }
        }

        internal bool Matches(WindowBinding other)
        {
            return other != null && Handle == other.Handle && Pid == other.Pid && ThreadId == other.ThreadId &&
                ProcessStart == other.ProcessStart && Lifetime == other.Lifetime && FocusGeneration == other.FocusGeneration;
        }
    }

    internal sealed class IdentityProof
    {
        internal readonly IdentitySource Source;
        internal readonly Guid AccountKey, SessionKey, ConversationKey;

        internal IdentityProof(IdentitySource source, Guid accountKey, Guid sessionKey, Guid conversationKey)
        {
            Source = source; AccountKey = accountKey; SessionKey = sessionKey; ConversationKey = conversationKey;
        }

        internal bool Valid
        {
            get { return Source == IdentitySource.IndependentAssistant && AccountKey != Guid.Empty &&
                SessionKey != Guid.Empty && ConversationKey != Guid.Empty; }
        }

        internal bool Matches(IdentityProof other)
        {
            return other != null && other.Valid && AccountKey == other.AccountKey &&
                SessionKey == other.SessionKey && ConversationKey == other.ConversationKey;
        }
    }

    internal sealed class AssistantSelection
    {
        internal readonly WindowBinding Window;
        internal readonly IdentityProof Identity;
        internal readonly CancellationToken Revoked;
        internal readonly DateTime ExpiresUtc;
        private readonly bool explicitAssistant;

        internal AssistantSelection(string selectedContact, bool group, bool confirmedFixedTest,
            WindowBinding window, IdentityProof identity, CancellationToken revoked, DateTime expiresUtc)
        {
            explicitAssistant = confirmedFixedTest && !group && selectedContact == "文件传输助手";
            Window = window; Identity = identity; Revoked = revoked; ExpiresUtc = expiresUtc;
        }

        internal bool Valid
        {
            get { return explicitAssistant && Window != null && Window.Valid && Identity != null && Identity.Valid &&
                Revoked.CanBeCanceled && !Revoked.IsCancellationRequested && ExpiresUtc.Kind == DateTimeKind.Utc; }
        }
    }

    internal sealed class EditorProof
    {
        internal readonly Guid ControlPair, Anchor;
        internal readonly long Tail;
        internal readonly bool Empty, Exact, Safe;

        internal EditorProof(Guid controlPair, Guid anchor, long tail, string input, bool uniqueVisibleControls,
            bool focused, bool noComposition, bool noIntervention, bool exclusive, bool noDialog)
        {
            ControlPair = controlPair; Anchor = anchor; Tail = tail;
            Empty = input == String.Empty; Exact = input == SingleTestMachine.FixedBody;
            Safe = uniqueVisibleControls && focused && noComposition && noIntervention && exclusive && noDialog &&
                controlPair != Guid.Empty && anchor != Guid.Empty && tail > 0;
        }

        internal bool SameAnchor(EditorProof other)
        {
            return other != null && ControlPair == other.ControlPair && Anchor == other.Anchor && Tail == other.Tail;
        }
    }

    internal sealed class EchoProof
    {
        internal readonly IdentityProof Identity;
        internal readonly WindowBinding Window;
        internal readonly Guid PriorAnchor;
        internal readonly long Position;
        internal readonly int Added;
        internal readonly bool FromSelf, Exact, Continuous, NoIntervention;
        internal readonly Delivery Status;

        internal EchoProof(IdentityProof identity, WindowBinding window, Guid priorAnchor, long position,
            int added, bool fromSelf, string body, bool continuous, bool noIntervention, Delivery status)
        {
            Identity = identity; Window = window; PriorAnchor = priorAnchor; Position = position;
            Added = added; FromSelf = fromSelf; Exact = body == SingleTestMachine.FixedBody;
            Continuous = continuous; NoIntervention = noIntervention; Status = status;
        }
    }

    internal sealed class SingleTestGrant
    {
        internal readonly Guid Operation;
        internal SingleTestGrant(Guid operation) { Operation = operation; }
    }
}
