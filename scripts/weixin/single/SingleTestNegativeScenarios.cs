using System;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal static partial class SingleTestSuite
    {
        private static bool Throws(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }

        private static void Negative()
        {
            DuplicateAndExpiry();
            ObjectAndWindow();
            DraftCompositionIntervention();
            DeviceFailures();
            CommitFailures();
            EchoFailures();
            RestartAndConcurrency();
            PersistentConsumption();
        }

        private static void DuplicateAndExpiry()
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("duplicate");
                var window = Window("duplicate", 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                Guid operation = Guid.NewGuid();
                SingleTestGrant grant = Issue(machine, clock, operation, subject, window);
                Check(grant != null && machine.Issue(operation, subject, window,
                    clock.UtcNow.AddMinutes(1)) == null, "duplicate-operation");

                clock.UtcNow = clock.UtcNow.AddMinutes(2);
                SingleTestOutcome expired = machine.Prepare(grant, stop.Token);
                Check(expired.State == SingleTestState.Rejected &&
                    expired.Block == SingleTestBlock.Expired, "expired");
                Check(device.Reads == 0 && device.Fills == 0, "expired-no-access");
            }
        }

        private static void ObjectAndWindow()
        {
            Check(Throws(delegate {
                new SingleTestSubject(SingleTestChatKind.None,
                    SingleTestFingerprint.Text("a"), SingleTestFingerprint.Text("s"),
                    SingleTestFingerprint.Text("c"));
            }), "wrong-kind");
            Check(Throws(delegate {
                new SingleTestWindow("", 7, true);
            }), "wrong-window-binding");

            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var grantSubject = Subject("grant");
                var grantWindow = Window("grant", 7);
                var device = new SyntheticSingleTestDevice(Subject("device"), Window("device", 8));
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), grantSubject, grantWindow);
                SingleTestOutcome outcome = machine.Prepare(grant, stop.Token);
                Check(outcome.State == SingleTestState.Blocked && device.Fills == 0, "window-mismatch");
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Rejected,
                    "window-mismatch-reuse");
            }
        }

        private static void AssertPrepareBlocked(bool dirty, bool composition, bool intervention,
            string code)
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject(code);
                var window = Window(code, 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.EmptyInput = !dirty;
                device.NoComposition = composition;
                device.NoIntervention = intervention;
                if (dirty) device.InputDigest = SingleTestFingerprint.Text("draft");
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), subject, window);
                SingleTestOutcome outcome = machine.Prepare(grant, stop.Token);
                Check(outcome.State == SingleTestState.Blocked && outcome.Consumed, code);
                Check(device.Fills == 0 && device.Invokes == 0, code + "-no-write");
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Rejected,
                    code + "-reuse");
            }
        }

        private static void DraftCompositionIntervention()
        {
            AssertPrepareBlocked(true, true, true, "dirty-input");
            AssertPrepareBlocked(false, false, true, "composition");
            AssertPrepareBlocked(false, true, false, "intervention");
        }

        private static void AssertPrepareFailure(Action<SyntheticSingleTestDevice> configure,
            int expectedFills, string code)
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject(code);
                var window = Window(code, 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                configure(device);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), subject, window);
                SingleTestOutcome outcome = machine.Prepare(grant, stop.Token);
                Check(outcome.State == SingleTestState.Blocked && outcome.Consumed, code);
                Check(device.Fills == expectedFills && device.Invokes == 0, code + "-count");
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Rejected,
                    code + "-reuse");
            }
        }

        private static void DeviceFailures()
        {
            AssertPrepareFailure(delegate(SyntheticSingleTestDevice device) {
                device.ReadThrows = true;
            }, 0, "read-throw");
            AssertPrepareFailure(delegate(SyntheticSingleTestDevice device) {
                device.FillThrows = true;
            }, 1, "fill-throw");
            AssertPrepareFailure(delegate(SyntheticSingleTestDevice device) {
                device.FillResult = false;
            }, 1, "fill-false");
            AssertPrepareFailure(delegate(SyntheticSingleTestDevice device) {
                device.ReadbackDigest = SingleTestFingerprint.Text("wrong");
            }, 1, "readback-mismatch");
        }

        private static void CommitFailures()
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("cancel");
                var window = Window("cancel", 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.Echo = SuccessEcho(subject, window, device.TailPosition);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                Guid operation = Guid.NewGuid();
                SingleTestGrant grant = Issue(machine, clock, operation, subject, window);
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Prepared, "cancel-prepare");
                machine.Cancel(operation);
                Check(machine.CommitAsync(grant, stop.Token).Result.State == SingleTestState.Rejected &&
                    device.Invokes == 0, "cancel-before-commit");
            }

            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("stopped");
                var window = Window("stopped", 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.Echo = SuccessEcho(subject, window, device.TailPosition);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), subject, window);
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Prepared, "stop-prepare");
                stop.Cancel();
                Check(machine.CommitAsync(grant, stop.Token).Result.State == SingleTestState.Rejected &&
                    device.Invokes == 0, "stop-before-commit");
            }

            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("foreign");
                var window = Window("foreign", 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.Echo = SuccessEcho(subject, window, device.TailPosition);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), subject, window);
                SingleTestGrant foreign = Issue(machine, clock, Guid.NewGuid(), subject, window);
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Prepared, "foreign-prepare");
                Check(machine.CommitAsync(foreign, stop.Token).Result.State == SingleTestState.Rejected &&
                    device.Invokes == 0, "wrong-operation");
            }

            AssertCommitFailure(delegate(SyntheticSingleTestDevice device) {
                device.InvokeResult = false;
            }, SingleTestState.Blocked, "invoke-false");
            AssertCommitFailure(delegate(SyntheticSingleTestDevice device) {
                device.InvokeThrows = true;
            }, SingleTestState.Blocked, "invoke-throw");
            AssertCommitFailure(delegate(SyntheticSingleTestDevice device) {
                device.ObserveNullsBeforeEcho = 1000;
            }, SingleTestState.Unknown, "observe-timeout");
            AssertCommitFailure(delegate(SyntheticSingleTestDevice device) {
                device.ObserveThrows = true;
            }, SingleTestState.Blocked, "observe-throw");
        }

        private static void AssertCommitFailure(Action<SyntheticSingleTestDevice> configure,
            SingleTestState expectedState, string code)
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject(code);
                var window = Window(code, 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.Echo = SuccessEcho(subject, window, device.TailPosition);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(25));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), subject, window);
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Prepared,
                    code + "-prepare");
                configure(device);
                SingleTestOutcome outcome = machine.CommitAsync(grant, stop.Token).Result;
                Check(outcome.State == expectedState && outcome.Consumed, code);
                Check(device.Invokes == 1, code + "-single-invoke");
                Check(machine.CommitAsync(grant, stop.Token).Result.State == SingleTestState.Rejected,
                    code + "-reuse");
            }
        }

    }
}
