using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal sealed class SingleTestMachine
    {
        internal const string FixedBody = "【IM-Helper 实机测试】这是一条验证发送与回显的测试消息，请忽略。";
        private enum Phase { Fresh, Issued, Filling, Prepared, Committing, Terminal }
        private readonly object gate = new object();
        private readonly ISingleTestDevice device;
        private readonly SingleTestFileLedger ledger;
        private readonly TimeSpan timeout;
        private readonly Stopwatch age = new Stopwatch();
        private readonly Stopwatch submission = new Stopwatch();
        private TimeSpan lifetime;
        private DateTime issuedUtc;
        private AssistantSelection selection;
        private SingleTestGrant issued;
        private EditorProof before;
        private Phase phase;

#if SINGLE_OFFLINE
        internal SingleTestMachine(ISingleTestDevice device, Guid sandbox, int timeoutMs = 10000)
        {
            ledger = new SingleTestFileLedger(sandbox);
            timeout = TimeSpan.FromMilliseconds(timeoutMs);
#else
        internal SingleTestMachine(ISingleTestDevice device)
        {
            ledger = new SingleTestFileLedger();
            timeout = TimeSpan.FromSeconds(10);
#endif
            if (device == null) throw new ArgumentNullException("device");
            this.device = device;
        }

        internal SingleTestGrant Issue(Guid operation, AssistantSelection target)
        {
            lock (gate)
            {
                if (phase != Phase.Fresh || operation == Guid.Empty || target == null || !target.Valid) return null;
                issuedUtc = DateTime.UtcNow;
                lifetime = target.ExpiresUtc - issuedUtc;
                if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromMinutes(1)) return null;
                phase = Phase.Terminal;
                age.Start();
                if (!ledger.TryConsume()) return null;
                selection = target;
                if (!Live()) return null;
                phase = Phase.Issued;
                return issued = new SingleTestGrant(operation);
            }
        }

        internal void Cancel(Guid operation)
        {
            lock (gate)
                if (issued != null && issued.Operation == operation) phase = Phase.Terminal;
        }

        private bool Live()
        {
            DateTime now = DateTime.UtcNow;
            return selection.Valid && now >= issuedUtc && now < selection.ExpiresUtc && age.Elapsed < lifetime &&
                (!submission.IsRunning || submission.Elapsed < timeout);
        }

        private bool Active(Phase expected)
        {
            lock (gate) return phase == expected && Live();
        }

        private bool Bound(Phase expected)
        {
            var window = selection.Window;
            return Active(expected) && device.ForegroundMatches(window.Handle) && Active(expected) &&
                window.Matches(device.CurrentBinding(window.Handle)) && Active(expected) &&
                device.ForegroundMatches(window.Handle) && Active(expected);
        }

        private bool Verified(Phase expected)
        {
            if (Bound(expected) && selection.Identity.Matches(device.Identify(selection.Window)) && Bound(expected))
                return true;
            lock (gate) if (phase == expected) phase = Phase.Terminal;
            return false;
        }

        private EditorProof Read(Phase expected, bool empty)
        {
            if (!Verified(expected)) return null;
            var proof = device.ReadVisible(() => Verified(expected));
            if (proof == null || !proof.Safe || !(empty ? proof.Empty : proof.Exact) ||
                (before != null && !before.SameAnchor(proof)) || !Verified(expected)) return null;
            return proof;
        }

        private bool Act(Phase expected, EditorProof frame)
        {
            bool filling = expected == Phase.Filling;
            int owner = Thread.CurrentThread.ManagedThreadId;
            int calls = 0;
            bool authorized = false;
            Func<bool> check = () => Thread.CurrentThread.ManagedThreadId == owner &&
                Interlocked.CompareExchange(ref calls, 1, 0) == 0 && (authorized = Read(expected, filling) != null);
            try
            {
                if (!Verified(expected)) return false;
                bool accepted = filling ? device.FillFixed(frame, check) : device.InvokeFixed(frame, check);
                return accepted && authorized && calls == 1 && Verified(expected);
            }
            finally { Interlocked.Exchange(ref calls, -1); }
        }

        internal SingleTestState Prepare(SingleTestGrant grant)
        {
            lock (gate)
            {
                if (phase != Phase.Issued || issued != grant) return SingleTestState.Rejected;
                phase = Phase.Filling;
            }
            try
            {
                before = Read(Phase.Filling, true);
                if (before != null && Act(Phase.Filling, before) && Read(Phase.Filling, false) != null)
                {
                    lock (gate)
                    {
                        if (phase == Phase.Filling && Live())
                        {
                            phase = Phase.Prepared;
                            return SingleTestState.Prepared;
                        }
                    }
                }
            }
            catch (Exception) { }
            Cancel(grant.Operation);
            return selection.Revoked.IsCancellationRequested ? SingleTestState.Cancelled : SingleTestState.Blocked;
        }

        internal async Task<SingleTestState> CommitAsync(SingleTestGrant grant)
        {
            lock (gate)
            {
                if (phase != Phase.Prepared || issued != grant) return SingleTestState.Rejected;
                phase = Phase.Committing;
                submission.Start();
            }
            try
            {
                var readback = Read(Phase.Committing, false);
                if (readback == null) return SingleTestState.Blocked;
                if (!Act(Phase.Committing, readback)) return SingleTestState.Unknown;
                while (Verified(Phase.Committing))
                {
                    var echo = device.ObserveVisible(before, () => Verified(Phase.Committing));
                    if (!Verified(Phase.Committing) || echo == null || !echo.Continuous || !echo.NoIntervention ||
                        !selection.Identity.Matches(echo.Identity) || !selection.Window.Matches(echo.Window) ||
                        echo.PriorAnchor != before.Anchor) return SingleTestState.Unknown;
                    if (echo.Status == Delivery.Pending && echo.Added == 0 && echo.Position == before.Tail)
                    {
                        await Task.Delay(100, selection.Revoked);
                        continue;
                    }
                    lock (gate)
                    {
                        if (phase != Phase.Committing || !Live() || echo.Added != 1 || !echo.FromSelf ||
                            !echo.Exact || echo.Position <= before.Tail) return SingleTestState.Unknown;
                        phase = Phase.Terminal;
                        if (echo.Status == Delivery.NewSelfBubble) return SingleTestState.Succeeded;
                        if (echo.Status == Delivery.FailureMarker) return SingleTestState.Failed;
                        return SingleTestState.Unknown;
                    }
                }
                return SingleTestState.Unknown;
            }
            catch (Exception) { return SingleTestState.Unknown; }
            finally { Cancel(grant.Operation); }
        }
    }
}
