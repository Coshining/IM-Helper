using System;
using IMHelper.WeixinDevice;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal enum SingleTestChatKind
    {
        None = 0,
        FileTransferAssistant = 1
    }

    internal enum SingleTestEchoKind
    {
        Unknown = 0,
        NewSelfBubble = 1,
        FailureMarker = 2
    }

    internal enum SingleTestGrantState
    {
        Unused = 0,
        Active = 1,
        Terminal = 2
    }

    internal enum SingleTestState
    {
        Rejected = 0,
        Prepared = 1,
        Succeeded = 2,
        Blocked = 3,
        Unknown = 4,
        Cancelled = 5
    }

    internal enum SingleTestBlock
    {
        None = 0,
        InvalidGrant = 1,
        DuplicateOperation = 2,
        ForeignProcess = 3,
        Expired = 4,
        Busy = 5,
        AlreadyConsumed = 6,
        NoPending = 7,
        WrongOperation = 8,
        Cancelled = 9,
        DeviceDenied = 10,
        InputNotVerified = 11,
        EchoNotVerified = 12,
        UnknownEcho = 13
    }

    internal sealed class SingleTestText
    {
        internal static readonly SingleTestText Fixed = new SingleTestText(
            "【IM-Helper 实机测试】这是一条验证发送与回显的测试消息，请忽略。");

        internal readonly string Value;
        internal readonly string Digest;

        private SingleTestText(string value)
        {
            Value = value;
            Digest = SingleTestFingerprint.Text(value);
        }

        internal bool Matches(SingleTestText other)
        {
            return other != null && Digest == other.Digest;
        }
    }

    internal sealed class SingleTestSubject
    {
        internal readonly SingleTestChatKind Kind;
        internal readonly string Account;
        internal readonly string Session;
        internal readonly string Chat;

        internal SingleTestSubject(SingleTestChatKind kind, string account, string session, string chat)
        {
            if (kind != SingleTestChatKind.FileTransferAssistant ||
                String.IsNullOrWhiteSpace(account) || String.IsNullOrWhiteSpace(session) ||
                String.IsNullOrWhiteSpace(chat)) throw new ArgumentException("无效单次测试对象");
            Kind = kind;
            Account = account;
            Session = session;
            Chat = chat;
        }

        internal bool Valid
        {
            get { return Kind == SingleTestChatKind.FileTransferAssistant && Account != null &&
                Session != null && Chat != null; }
        }

        internal bool Matches(SingleTestSubject other)
        {
            return other != null && Kind == other.Kind && Account == other.Account &&
                Session == other.Session && Chat == other.Chat;
        }
    }

    internal sealed class SingleTestWindow
    {
        internal readonly string Binding;
        internal readonly long FocusGeneration;
        internal readonly bool Foreground;

        internal SingleTestWindow(string binding, long focusGeneration, bool foreground)
        {
            if (String.IsNullOrWhiteSpace(binding) || focusGeneration <= 0 || !foreground)
                throw new ArgumentException("无效单次测试窗口绑定");
            Binding = binding;
            FocusGeneration = focusGeneration;
            Foreground = foreground;
        }

        internal bool Valid
        {
            get { return !String.IsNullOrWhiteSpace(Binding) && FocusGeneration > 0 && Foreground; }
        }

        internal bool Matches(SingleTestWindow other)
        {
            return other != null && Binding == other.Binding && FocusGeneration == other.FocusGeneration;
        }
    }

    internal sealed class SingleTestSnapshot
    {
        internal readonly SingleTestSubject Subject;
        internal readonly SingleTestWindow Window;
        internal readonly long TailPosition;
        internal readonly bool EmptyInput;
        internal readonly bool NoComposition;
        internal readonly bool NoIntervention;
        internal readonly string InputDigest;
        internal readonly Reading Reading;

        internal SingleTestSnapshot(SingleTestSubject subject, SingleTestWindow window, long tailPosition,
            bool emptyInput, bool noComposition, bool noIntervention, string inputDigest, Reading reading)
        {
            if (subject == null || !subject.Valid || window == null || !window.Valid || tailPosition < 0 ||
                inputDigest == null) throw new ArgumentException("无效单次测试快照");
            Subject = subject;
            Window = window;
            TailPosition = tailPosition;
            EmptyInput = emptyInput;
            NoComposition = noComposition;
            NoIntervention = noIntervention;
            InputDigest = inputDigest;
            Reading = reading;
        }

        internal bool BaseReady
        {
            get { return Subject != null && Subject.Valid && Window != null && Window.Valid &&
                TailPosition >= 0 && NoComposition && NoIntervention && !String.IsNullOrWhiteSpace(InputDigest); }
        }

        internal bool ReadyForFill
        {
            get { return BaseReady && EmptyInput; }
        }

        internal bool ReadyAfterFill(SingleTestText text)
        {
            return BaseReady && !EmptyInput && text != null && InputDigest == text.Digest;
        }
    }

    internal sealed class SingleTestEcho
    {
        internal readonly SingleTestSubject Subject;
        internal readonly SingleTestWindow Window;
        internal readonly SingleTestEchoKind Kind;
        internal readonly long Position;
        internal readonly bool FromSelf;
        internal readonly bool Unique;
        internal readonly string BodyDigest;

        internal SingleTestEcho(SingleTestSubject subject, SingleTestWindow window, SingleTestEchoKind kind,
            long position, bool fromSelf, bool unique, string bodyDigest)
        {
            if (subject == null || !subject.Valid || window == null || !window.Valid || position < 0 ||
                String.IsNullOrWhiteSpace(bodyDigest)) throw new ArgumentException("无效单次测试回显");
            Subject = subject;
            Window = window;
            Kind = kind;
            Position = position;
            FromSelf = fromSelf;
            Unique = unique;
            BodyDigest = bodyDigest;
        }
    }

    internal sealed class SingleTestGrant
    {
        internal readonly Guid Id;
        internal readonly SingleTestSubject Subject;
        internal readonly SingleTestWindow Window;
        internal readonly string BodyDigest;
        internal readonly DateTime IssuedUtc;
        internal readonly DateTime ExpiresUtc;
        internal readonly Guid ProcessEpoch;
        private SingleTestGrantState state;

        internal SingleTestGrant(Guid id, SingleTestSubject subject, SingleTestWindow window,
            SingleTestText text, DateTime issuedUtc, DateTime expiresUtc, Guid processEpoch)
        {
            if (id == Guid.Empty || subject == null || !subject.Valid || window == null || !window.Valid ||
                text == null || !text.Matches(SingleTestText.Fixed) || issuedUtc.Kind != DateTimeKind.Utc ||
                expiresUtc.Kind != DateTimeKind.Utc || expiresUtc <= issuedUtc || processEpoch == Guid.Empty)
                throw new ArgumentException("无效单次测试授权");
            Id = id;
            Subject = subject;
            Window = window;
            BodyDigest = text.Digest;
            IssuedUtc = issuedUtc;
            ExpiresUtc = expiresUtc;
            ProcessEpoch = processEpoch;
            state = SingleTestGrantState.Unused;
        }

        internal SingleTestGrantState State
        {
            get { return state; }
        }

        internal bool Activate(Guid processEpoch)
        {
            if (state != SingleTestGrantState.Unused || ProcessEpoch != processEpoch) return false;
            state = SingleTestGrantState.Active;
            return true;
        }

        internal bool Terminate()
        {
            if (state == SingleTestGrantState.Terminal) return false;
            state = SingleTestGrantState.Terminal;
            return true;
        }

        internal bool Expired(ISingleTestClock clock)
        {
            DateTime now = clock.UtcNow;
            return now.Kind != DateTimeKind.Utc || now < IssuedUtc || now >= ExpiresUtc;
        }
    }

    internal sealed class SingleTestOutcome
    {
        internal readonly SingleTestState State;
        internal readonly SingleTestBlock Block;
        internal readonly SingleTestEcho Echo;
        internal readonly bool Consumed;

        internal SingleTestOutcome(SingleTestState state, SingleTestBlock block, SingleTestEcho echo, bool consumed)
        {
            State = state;
            Block = block;
            Echo = echo;
            Consumed = consumed;
        }

        internal bool Success
        {
            get { return State == SingleTestState.Succeeded; }
        }
    }
}
