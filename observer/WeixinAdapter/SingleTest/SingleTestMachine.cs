using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal sealed class SingleTestMachine
    {
        private sealed class Pending
        {
            internal readonly SingleTestGrant Grant;
            internal SingleTestSnapshot Before;
            internal SingleTestSnapshot Readback;
            internal bool Committing;

            internal Pending(SingleTestGrant grant)
            {
                Grant = grant;
            }
        }

        private readonly object gate = new object();
        private readonly ISingleTestDevice device;
        private readonly ISingleTestClock clock;
        private readonly Guid processEpoch;
        private readonly TimeSpan echoTimeout;
        private readonly HashSet<Guid> operationNumbers = new HashSet<Guid>();
        private readonly ISingleTestConsumptionStore consumptionStore;
        private bool grantIssued;
        private Pending pending;

        internal SingleTestMachine(ISingleTestDevice device, ISingleTestClock clock,
            Guid processEpoch, TimeSpan echoTimeout)
            : this(device, clock, processEpoch, echoTimeout,
                new SingleTestFileLedger(SingleTestFileLedger.DefaultDirectory()))
        {
        }

        internal SingleTestMachine(ISingleTestDevice device, ISingleTestClock clock,
            Guid processEpoch, TimeSpan echoTimeout, ISingleTestConsumptionStore consumptionStore)
        {
            if (device == null || clock == null || processEpoch == Guid.Empty || echoTimeout <= TimeSpan.Zero ||
                consumptionStore == null)
                throw new ArgumentException("无效单次测试状态机");
            this.device = device;
            this.clock = clock;
            this.processEpoch = processEpoch;
            this.echoTimeout = echoTimeout;
            this.consumptionStore = consumptionStore;
        }

        internal SingleTestGrant Issue(Guid operation, SingleTestSubject subject,
            SingleTestWindow window, DateTime expiresUtc)
        {
            lock (gate)
            {
                if (operation == Guid.Empty || operationNumbers.Contains(operation) || grantIssued)
                    return null;
                if (subject == null || !subject.Valid || window == null || !window.Valid)
                    return null;
                try
                {
                    if (consumptionStore.IsConsumed()) return null;
                }
                catch (Exception)
                {
                    return null;
                }
                SingleTestGrant grant;
                try
                {
                    grant = new SingleTestGrant(operation, subject, window, SingleTestText.Fixed,
                        clock.UtcNow, expiresUtc, processEpoch);
                }
                catch (ArgumentException)
                {
                    return null;
                }
                if (!operationNumbers.Add(operation)) return null;
                grantIssued = true;
                return grant;
            }
        }

        internal SingleTestOutcome Prepare(SingleTestGrant grant, CancellationToken stop)
        {
            if (grant == null || !stop.CanBeCanceled || stop.IsCancellationRequested)
                return Rejected(grant, SingleTestBlock.InvalidGrant, false);

            SingleTestBlock startBlock;
            Pending current;
            lock (gate)
            {
                startBlock = StartBlock(grant, stop);
                if (startBlock != SingleTestBlock.None)
                    return Rejected(grant, startBlock, grant.State != SingleTestGrantState.Unused);
                if (pending != null) return Rejected(grant, SingleTestBlock.Busy, true);
                if (!grant.Activate(processEpoch))
                    return Rejected(grant, SingleTestBlock.AlreadyConsumed, true);
                current = pending = new Pending(grant);
            }

            try
            {
                if (!Consume(grant)) return Fail(grant, SingleTestBlock.AlreadyConsumed);
                SingleTestSnapshot before = ReadFrame(grant, stop);
                if (before == null || !before.ReadyForFill || !before.Subject.Matches(grant.Subject) ||
                    !before.Window.Matches(grant.Window) || !before.Window.Foreground ||
                    !before.NoComposition || !before.NoIntervention || !Active(grant, stop))
                    return Fail(grant, SingleTestBlock.DeviceDenied);

                current.Before = before;
                bool filled = device.Fill(before, SingleTestText.Fixed, () => Active(grant, stop));
                if (!filled || !Active(grant, stop))
                    return Fail(grant, SingleTestBlock.DeviceDenied);

                SingleTestSnapshot readback = ReadFrame(grant, stop);
                if (readback == null || !readback.ReadyAfterFill(SingleTestText.Fixed) ||
                    !readback.Subject.Matches(grant.Subject) || !readback.Window.Matches(grant.Window) ||
                    !readback.Window.Foreground || !readback.NoComposition || !readback.NoIntervention ||
                    !Active(grant, stop))
                    return Fail(grant, SingleTestBlock.InputNotVerified);

                bool accepted;
                lock (gate)
                {
                    accepted = pending == current && ActiveUnlocked(grant, stop);
                    if (accepted) current.Readback = readback;
                }
                if (!accepted) return Fail(grant, SingleTestBlock.DeviceDenied);
                return new SingleTestOutcome(SingleTestState.Prepared, SingleTestBlock.None, null, true);
            }
            catch (OperationCanceledException)
            {
                return Fail(grant, SingleTestBlock.Cancelled);
            }
            catch (Exception)
            {
                return Fail(grant, SingleTestBlock.DeviceDenied);
            }
        }

        internal async Task<SingleTestOutcome> CommitAsync(SingleTestGrant grant, CancellationToken stop)
        {
            if (grant == null || !stop.CanBeCanceled || stop.IsCancellationRequested)
                return Rejected(grant, SingleTestBlock.InvalidGrant, false);

            Pending current;
            SingleTestBlock startBlock;
            lock (gate)
            {
                current = pending;
                startBlock = CommitBlock(grant, stop);
                if (startBlock != SingleTestBlock.None)
                    return Rejected(grant, startBlock, grant.State != SingleTestGrantState.Unused);
                if (current == null || current.Grant != grant || current.Readback == null ||
                    current.Committing)
                    return Rejected(grant, SingleTestBlock.NoPending, true);
                current.Committing = true;
            }

            try
            {
                if (!Active(grant, stop)) return Fail(grant, SingleTestBlock.Cancelled);
                bool invoked = device.Invoke(current.Before, SingleTestText.Fixed, () => Active(grant, stop));
                if (!invoked || !Active(grant, stop))
                    return Fail(grant, SingleTestBlock.DeviceDenied);

                var watch = Stopwatch.StartNew();
                while (watch.Elapsed < echoTimeout)
                {
                    if (!Active(grant, stop)) return Fail(grant, SingleTestBlock.Cancelled);
                    SingleTestEcho echo = device.Observe(current.Before);
                    if (echo != null)
                    {
                        if (!Active(grant, stop)) return Fail(grant, SingleTestBlock.Cancelled);
                        if (!EchoVerified(echo, grant, current.Before))
                            return Fail(grant, SingleTestBlock.EchoNotVerified);
                        return Succeed(grant, echo);
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(10), stop);
                }
                return Fail(grant, SingleTestBlock.UnknownEcho);
            }
            catch (OperationCanceledException)
            {
                return Fail(grant, SingleTestBlock.Cancelled);
            }
            catch (Exception)
            {
                return Fail(grant, SingleTestBlock.DeviceDenied);
            }
        }

        internal void Cancel(Guid operation)
        {
            if (operation == Guid.Empty) return;
            lock (gate)
            {
                Pending current = pending;
                if (current != null && current.Grant.Id == operation)
                {
                    current.Grant.Terminate();
                    pending = null;
                }
            }
        }

        private SingleTestBlock StartBlock(SingleTestGrant grant, CancellationToken stop)
        {
            if (grant == null || !stop.CanBeCanceled || stop.IsCancellationRequested)
                return SingleTestBlock.InvalidGrant;
            if (grant.State != SingleTestGrantState.Unused) return SingleTestBlock.AlreadyConsumed;
            if (grant.ProcessEpoch != processEpoch) return SingleTestBlock.ForeignProcess;
            if (!operationNumbers.Contains(grant.Id)) return SingleTestBlock.InvalidGrant;
            if (grant.Expired(clock)) return SingleTestBlock.Expired;
            return SingleTestBlock.None;
        }

        private SingleTestBlock CommitBlock(SingleTestGrant grant, CancellationToken stop)
        {
            if (grant == null || !stop.CanBeCanceled || stop.IsCancellationRequested)
                return SingleTestBlock.InvalidGrant;
            if (grant.State != SingleTestGrantState.Active) return SingleTestBlock.AlreadyConsumed;
            if (grant.ProcessEpoch != processEpoch) return SingleTestBlock.ForeignProcess;
            if (!operationNumbers.Contains(grant.Id)) return SingleTestBlock.InvalidGrant;
            if (grant.Expired(clock)) return SingleTestBlock.Expired;
            return SingleTestBlock.None;
        }

        private bool Active(SingleTestGrant grant, CancellationToken stop)
        {
            lock (gate) return ActiveUnlocked(grant, stop);
        }

        private bool ActiveUnlocked(SingleTestGrant grant, CancellationToken stop)
        {
            return grant != null && stop.CanBeCanceled && !stop.IsCancellationRequested &&
                pending != null && pending.Grant == grant &&
                grant.State == SingleTestGrantState.Active && grant.ProcessEpoch == processEpoch &&
                !grant.Expired(clock);
        }

        private SingleTestSnapshot ReadFrame(SingleTestGrant grant, CancellationToken stop)
        {
            return device.Read(() => Active(grant, stop));
        }

        private bool Consume(SingleTestGrant grant)
        {
            return consumptionStore.TryConsume();
        }

        private static bool EchoVerified(SingleTestEcho echo, SingleTestGrant grant, SingleTestSnapshot before)
        {
            return echo != null && echo.Kind == SingleTestEchoKind.NewSelfBubble &&
                echo.FromSelf && echo.Unique && echo.Position > before.TailPosition &&
                echo.BodyDigest == grant.BodyDigest && echo.Subject.Matches(grant.Subject) &&
                echo.Window.Matches(grant.Window) && echo.Window.Foreground;
        }

        private SingleTestOutcome Succeed(SingleTestGrant grant, SingleTestEcho echo)
        {
            Finish(grant);
            return new SingleTestOutcome(SingleTestState.Succeeded, SingleTestBlock.None, echo, true);
        }

        private SingleTestOutcome Fail(SingleTestGrant grant, SingleTestBlock block)
        {
            Finish(grant);
            SingleTestState state = block == SingleTestBlock.Cancelled
                ? SingleTestState.Cancelled
                : block == SingleTestBlock.UnknownEcho
                    ? SingleTestState.Unknown
                    : SingleTestState.Blocked;
            return new SingleTestOutcome(state, block, null, true);
        }

        private void Finish(SingleTestGrant grant)
        {
            lock (gate)
            {
                if (pending != null && grant != null && pending.Grant == grant) pending = null;
                if (grant != null) grant.Terminate();
            }
        }

        private static SingleTestOutcome Rejected(SingleTestGrant grant, SingleTestBlock block, bool consumed)
        {
            return new SingleTestOutcome(SingleTestState.Rejected, block, null, consumed);
        }
    }
}
