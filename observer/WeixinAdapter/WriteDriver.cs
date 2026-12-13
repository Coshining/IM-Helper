#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.App;
using IMHelper.Decisions;

namespace IMHelper.WeixinDevice
{
    internal interface IChatDevice
    {
        Reading Read();
        string Input(Reading frame);
        bool Fill(Reading frame, string text, Func<bool> allowed);
        bool Invoke(Reading frame, string text, Func<bool> allowed);
        Echo Observe(Reading frame);
    }

    internal sealed class WriteDriver : IWriteDriver
    {
        private sealed class Ticket
        {
            internal readonly Guid Id;
            internal readonly DesktopTurn Turn;
            internal readonly Preview Preview;
            internal readonly Reading Before;
            internal readonly CancellationToken Stop;
            internal readonly Stopwatch Age = Stopwatch.StartNew();
            internal bool Readback, HostChecked, Consumed;

            internal Ticket(Guid id, DesktopTurn turn, Preview preview, Reading before, CancellationToken stop)
            {
                Id = id; Turn = turn; Preview = preview; Before = before; Stop = stop;
            }
        }

        private readonly Func<DesktopScope, IChatDevice> connect;
        private readonly HashSet<Guid> spent = new HashSet<Guid>();
        private VerifiedChat session;
        private IChatDevice device;
        private volatile Ticket pending;
        private readonly object bindingLock = new object();
        private int inFlight;
        private DesktopScope previewScope;
        private PreviewSession preview;
        internal Func<string, string, bool, bool> Permitted { get; set; }

        internal PreviewSession PreviewFor(DesktopScope scope)
        {
            return scope == previewScope && preview != null && preview.Available ? preview : null;
        }

        internal IDesktopObserver Daily(DesktopScope scope)
        {
            var verified = Bind(scope);
            if (device != null || !Allowed(scope)) return verified;
            lock (bindingLock)
            {
                previewScope = scope;
                return preview = new PreviewSession(scope, () => Allowed(scope));
            }
        }

        internal bool EmptyFor(Func<VerifiedIdentity, bool> matches)
        {
            lock (bindingLock)
            {
                var identity = session == null ? null : session.CachedIdentity;
                var ticket = pending;
                return (preview == null || preview.Quiescent) && Volatile.Read(ref inFlight) == 0 && (ticket == null || !matches(ticket.Turn.Identity)) &&
                    (identity == null ? device == null : !matches(identity));
            }
        }

        private bool Allowed(DesktopScope scope)
        {
            return !scope.Synthetic && !WindowGrant.Restricted(scope) && scope.CanAccess(VerifiedChat.Plugin) &&
                (Permitted == null || Permitted(scope.Account, scope.Contact, scope.Group));
        }

        internal bool Drain(Func<VerifiedIdentity, bool> matches)
        {
            lock (bindingLock)
            {
                if (preview != null && !preview.Quiescent) return false;
                var identity = session == null ? null : session.CachedIdentity;
                var ticket = pending;
                if (identity == null && ticket != null) identity = ticket.Turn.Identity;
                if (identity != null && !matches(identity)) return true;
                if (Volatile.Read(ref inFlight) != 0) return false;
                if (identity == null) return device == null;
                if (ticket != null && ticket.Turn.Identity != identity) return false;
                pending = null;
                device = null;
                session.Dispose();
                return identity.Revoked.IsCancellationRequested && session.CachedIdentity == null;
            }
        }

        internal WriteDriver(Func<DesktopScope, IChatDevice> connect) { this.connect = connect; }

        internal IDesktopObserver Bind(DesktopScope scope)
        {
            lock (bindingLock)
            {
                if (preview != null) preview.Dispose();
                preview = null; previewScope = null;
                if (session != null) session.Dispose();
                pending = null;
                device = Allowed(scope) ? connect(scope) : null;
                return session = new VerifiedChat(scope, () => {
                    Interlocked.Increment(ref inFlight);
                    try
                    {
                        var current = device;
                        if (current == null || !Allowed(scope)) return null;
                        var frame = current.Read();
                        return current == device && Allowed(scope) ? frame : null;
                    }
                    finally { Interlocked.Decrement(ref inFlight); }
                });
            }
        }

        private bool Active(Ticket ticket)
        {
            return Allowed(ticket.Turn.Scope) && pending == ticket &&
                !ticket.Stop.IsCancellationRequested && !ticket.Turn.Stop.IsCancellationRequested &&
                !ticket.Turn.Scope.Stop.IsCancellationRequested && !ticket.Turn.Identity.Revoked.IsCancellationRequested;
        }

        private bool Ready(Ticket ticket)
        {
            return Active(ticket) && ticket.Age.ElapsedMilliseconds < 4000 && ticket.Preview.ExpiresUtc > DateTime.UtcNow &&
                ticket.Before == session.Match(ticket.Turn) && Active(ticket);
        }

        private Verification Verify(Ticket ticket)
        {
            if (!Ready(ticket)) return null;
            var frame = ticket.Before;
            string readback = device.Input(frame);
            if (readback != ticket.Preview.Body || !Ready(ticket)) return null;
            var context = frame.Context(ticket.Turn.Baseline);
            return new Verification { Target = frame.Target, IdentityKnown = context.IdentityVerified,
                Authorized = context.Authorized, TargetBound = true, LatestRound = true,
                EmptyInputBeforeFill = true, NoComposition = true, NoDialog = true, FocusVerified = true,
                MethodVerified = true, NoIntervention = true, DesktopExclusive = true, TailPosition = frame.Tail,
                ExactReadback = readback, PublicSourcesVerified = frame.PublicOnly, StillUnanswered = frame.Unanswered,
                SpeakerVerified = !frame.Target.Group || frame.GroupVerified,
                DirectMentionVerified = context.Round.Mention == Mention.DirectVerified };
        }

        public WriteContext Inspect(DesktopTurn turn)
        {
            Interlocked.Increment(ref inFlight);
            try { return InspectCore(turn); }
            finally { Interlocked.Decrement(ref inFlight); }
        }

        private WriteContext InspectCore(DesktopTurn turn)
        {
            var frame = session == null ? null : session.Match(turn);
            if (frame == null) return null;
            var context = frame.Context(turn.Baseline);
            var ticket = pending;
            if (ticket != null && ticket.Turn == turn && ticket.Readback && !ticket.Consumed)
            {
                context.HostCheck = Verify(ticket);
                ticket.HostChecked = context.HostCheck != null;
                if (!ticket.HostChecked) Cancel(ticket.Id);
            }
            return context;
        }

        public Verification Prepare(DesktopTurn turn, Guid intent, Preview preview, CancellationToken stop)
        {
            Interlocked.Increment(ref inFlight);
            try { return PrepareCore(turn, intent, preview, stop); }
            finally { Interlocked.Decrement(ref inFlight); }
        }

        private Verification PrepareCore(DesktopTurn turn, Guid intent, Preview preview, CancellationToken stop)
        {
            if (turn == null || WindowGrant.Restricted(turn.Scope) || session == null || pending != null || intent == Guid.Empty || !stop.CanBeCanceled ||
                stop.IsCancellationRequested || preview == null || String.IsNullOrWhiteSpace(preview.Body) ||
                preview.Body.Contains("\0") || preview.ExpiresUtc.Kind != DateTimeKind.Utc ||
                preview.Review == null || preview.Review.Level == Risk.Block || !spent.Add(intent)) return null;
            var frame = session.Match(turn);
            if (frame == null || !frame.Target.Matches(preview.Target) || !frame.Unanswered ||
                frame.SourcePosition <= 0 || frame.SourcePosition != turn.Identity.SourcePosition ||
                !frame.WriteAllowed || !frame.AutoAllowed || !frame.Continuous || String.IsNullOrEmpty(frame.InputId) ||
                (frame.Target.Group && (!frame.PublicOnly || !frame.GroupVerified))) return null;
            var ticket = pending = new Ticket(intent, turn, preview, frame, stop);
            try
            {
                if (!Ready(ticket) || device.Input(frame) != String.Empty || !Ready(ticket) ||
                    !device.Fill(frame, preview.Body, () => Ready(ticket))) return null;
                var check = Verify(ticket);
                ticket.Readback = check != null;
                return check;
            }
            finally { if (!ticket.Readback) Cancel(intent); }
        }

        private bool Approved(Ticket ticket, Operation operation, CancellationToken stop)
        {
            if (!stop.CanBeCanceled || stop.IsCancellationRequested || !Ready(ticket) || !ticket.HostChecked ||
                operation.Status != Stage.Submitting || operation.Digest != ticket.Preview.Digest ||
                !ticket.Before.Target.Matches(operation.Target) || operation.TailPosition != ticket.Before.Tail ||
                operation.ExpiresUtc.Kind != DateTimeKind.Utc || operation.ExpiresUtc <= DateTime.UtcNow ||
                operation.ExpiresUtc > ticket.Preview.ExpiresUtc || operation.StartedUtc.Kind != DateTimeKind.Utc ||
                operation.StartedUtc > DateTime.UtcNow || DateTime.UtcNow - operation.StartedUtc > TimeSpan.FromSeconds(4))
                return false;
            if (operation.Source == Authority.Managed)
            {
                var context = ticket.Before.Context(ticket.Turn.Baseline);
                return context.W4 && context.Round.Origin == Origin.Live && ticket.Preview.Review.Level == Risk.Routine &&
                    (!context.Target.Group || context.Round.Mention == Mention.DirectVerified);
            }
            return operation.Source == Authority.PersonalApproval ||
                (operation.Source == Authority.Confirm && ticket.Preview.Review.Level < Risk.Personal);
        }

        public async Task<Echo> CommitAsync(DesktopTurn turn, Operation operation, CancellationToken stop)
        {
            Interlocked.Increment(ref inFlight);
            try { return await CommitCore(turn, operation, stop); }
            finally { Interlocked.Decrement(ref inFlight); }
        }

        private async Task<Echo> CommitCore(DesktopTurn turn, Operation operation, CancellationToken stop)
        {
            var ticket = pending;
            if (ticket == null || ticket.Consumed || operation == null || operation.Id != ticket.Id) return null;
            ticket.Consumed = true;
            try
            {
                var watch = Stopwatch.StartNew();
                if (turn != ticket.Turn || !Approved(ticket, operation, stop) || Verify(ticket) == null ||
                    !device.Invoke(ticket.Before, ticket.Preview.Body, () => Approved(ticket, operation, stop))) return null;
                while (watch.ElapsedMilliseconds < 9800 && Active(ticket) && !stop.IsCancellationRequested)
                {
                    var result = device.Observe(ticket.Before);
                    if (result != null)
                    {
                        if (!Active(ticket) || stop.IsCancellationRequested || watch.ElapsedMilliseconds >= 10000 ||
                            !ticket.Before.Target.Matches(result.Target) || result.Position <= ticket.Before.Tail ||
                            !result.FromSelf || result.Body != ticket.Preview.Body ||
                            (result.Kind != EchoKind.NewSelfBubble && result.Kind != EchoKind.FailureMarker)) return null;
                        result.Operation = ticket.Id;
                        return result;
                    }
                    await Task.Delay(120, stop);
                }
                return null;
            }
            catch (Exception) { return null; }
            finally { Cancel(ticket.Id); }
        }

        public void Cancel(Guid intent)
        {
            if (intent == Guid.Empty) return;
            spent.Add(intent);
            var ticket = pending;
            if (ticket != null && ticket.Id == intent) pending = null;
        }
    }
}
#endif
