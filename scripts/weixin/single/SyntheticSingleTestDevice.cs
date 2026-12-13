#if SINGLE_OFFLINE
using System;
using System.Threading;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal sealed class SyntheticSingleTestDevice : ISingleTestDevice, IDisposable
    {
        internal readonly CancellationTokenSource Stop = new CancellationTokenSource();
        internal readonly Guid Sandbox = Guid.NewGuid();
        internal WindowBinding Window = Binding();
        internal IdentityProof Identity = new IdentityProof(IdentitySource.IndependentAssistant,
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        internal Guid Pair = Guid.NewGuid(), Anchor = Guid.NewGuid();
        internal long Tail = 10;
        internal int Foregrounds, Bindings, Identities, Reads, Fills, Invokes, Observes;
        internal bool Foreground = true, Unique = true, Focused = true, ClearIme = true,
            Uninterrupted = true, Exclusive = true, NoDialog = true;
        internal string Draft = String.Empty;
        internal Action BeforeFill, BeforeInvoke, AfterFill, AfterInvoke;
        internal Func<EchoProof> Echo;
        internal Func<bool> Saved;

        internal static WindowBinding Binding(int handle = 1, int pid = 2, int thread = 3,
            long start = 4, long lifetime = 5, long focus = 6)
        {
            return new WindowBinding(new IntPtr(handle), pid, thread, start, lifetime, focus);
        }

        internal AssistantSelection Select(string contact = "文件传输助手", bool group = false,
            bool confirmed = true, int seconds = 30)
        {
            return new AssistantSelection(contact, group, confirmed, Window, Identity,
                Stop.Token, DateTime.UtcNow.AddSeconds(seconds));
        }

        public bool ForegroundMatches(IntPtr selected)
        {
            Foregrounds++;
            return Foreground && Window.Handle == selected;
        }

        public WindowBinding CurrentBinding(IntPtr selected) { Bindings++; return Window; }
        public IdentityProof Identify(WindowBinding selected) { Identities++; return Identity; }

        public EditorProof ReadVisible(Func<bool> allowed)
        {
            if (!allowed()) return null;
            Reads++;
            return new EditorProof(Pair, Anchor, Tail, Draft, Unique, Focused, ClearIme,
                Uninterrupted, Exclusive, NoDialog);
        }

        public bool FillFixed(EditorProof before, Func<bool> authorizeOnce)
        {
            Saved = authorizeOnce;
            if (BeforeFill != null) BeforeFill();
            if (!authorizeOnce()) return false;
            Fills++;
            Draft = SingleTestMachine.FixedBody;
            if (AfterFill != null) AfterFill();
            return true;
        }

        public bool InvokeFixed(EditorProof readback, Func<bool> authorizeOnce)
        {
            Saved = authorizeOnce;
            if (BeforeInvoke != null) BeforeInvoke();
            if (!authorizeOnce()) return false;
            Invokes++;
            if (AfterInvoke != null) AfterInvoke();
            return true;
        }

        internal EchoProof Result(Delivery status = Delivery.NewSelfBubble, int added = 1, long position = 11,
            bool self = true, string body = SingleTestMachine.FixedBody, bool continuous = true,
            bool uninterrupted = true, Guid? anchor = null, IdentityProof identity = null, WindowBinding window = null)
        {
            return new EchoProof(identity ?? Identity, window ?? Window, anchor ?? Anchor, position,
                added, self, body, continuous, uninterrupted, status);
        }

        public EchoProof ObserveVisible(EditorProof before, Func<bool> allowed)
        {
            if (!allowed()) return null;
            Observes++;
            return Echo == null ? Result() : Echo();
        }

        public void Dispose() { Stop.Dispose(); }
    }
}
#endif
