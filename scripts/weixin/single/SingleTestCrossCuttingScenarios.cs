using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal static partial class SingleTestSuite
    {
        private static void AssertEchoFailure(SingleTestEcho echo, string code)
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject(code);
                var window = Window(code, 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.Echo = echo;
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), subject, window);
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Prepared,
                    code + "-prepare");
                SingleTestOutcome outcome = machine.CommitAsync(grant, stop.Token).Result;
                Check(outcome.State == SingleTestState.Blocked &&
                    outcome.Block == SingleTestBlock.EchoNotVerified, code);
                Check(device.Invokes == 1, code + "-single-invoke");
            }
        }

        private static void EchoFailures()
        {
            var subject = Subject("echo");
            var window = Window("echo", 7);
            AssertEchoFailure(Echo(subject, window, SingleTestEchoKind.NewSelfBubble, 11,
                true, true, SingleTestFingerprint.Text("other")), "echo-body");
            AssertEchoFailure(Echo(subject, window, SingleTestEchoKind.FailureMarker, 11,
                true, true, SingleTestText.Fixed.Digest), "echo-marker");
            AssertEchoFailure(Echo(subject, window, SingleTestEchoKind.NewSelfBubble, 11,
                false, true, SingleTestText.Fixed.Digest), "echo-not-self");
            AssertEchoFailure(Echo(subject, window, SingleTestEchoKind.NewSelfBubble, 11,
                true, false, SingleTestText.Fixed.Digest), "echo-duplicate");
            AssertEchoFailure(Echo(subject, window, SingleTestEchoKind.NewSelfBubble, 10,
                true, true, SingleTestText.Fixed.Digest), "echo-position");
            AssertEchoFailure(Echo(Subject("other"), window, SingleTestEchoKind.NewSelfBubble, 11,
                true, true, SingleTestText.Fixed.Digest), "echo-subject");
            AssertEchoFailure(Echo(subject, Window("other", 8), SingleTestEchoKind.NewSelfBubble, 11,
                true, true, SingleTestText.Fixed.Digest), "echo-window");
        }

        private static void RestartAndConcurrency()
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("restart");
                var window = Window("restart", 7);
                var oldDevice = new SyntheticSingleTestDevice(subject, window);
                var oldMachine = NewMachine(oldDevice, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(oldMachine, clock, Guid.NewGuid(), subject, window);
                var newDevice = new SyntheticSingleTestDevice(subject, window);
                var newMachine = NewMachine(newDevice, clock, TimeSpan.FromMilliseconds(20));
                SingleTestOutcome outcome = newMachine.Prepare(grant, stop.Token);
                Check(outcome.State == SingleTestState.Rejected &&
                    outcome.Block == SingleTestBlock.ForeignProcess, "restart-foreign");
                Check(newDevice.Reads == 0 && newDevice.Fills == 0, "restart-no-access");
            }

            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("concurrent");
                var window = Window("concurrent", 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.Echo = SuccessEcho(subject, window, device.TailPosition);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(20));
                SingleTestGrant grant = Issue(machine, clock, Guid.NewGuid(), subject, window);
                SingleTestOutcome first = null;
                SingleTestOutcome second = null;
                using (var ready = new ManualResetEvent(false))
                {
                    var one = Task.Run(delegate {
                        ready.WaitOne();
                        first = machine.Prepare(grant, stop.Token);
                    });
                    var two = Task.Run(delegate {
                        ready.WaitOne();
                        second = machine.Prepare(grant, stop.Token);
                    });
                    ready.Set();
                    Task.WaitAll(one, two);
                }
                bool onePrepared = first != null && first.State == SingleTestState.Prepared &&
                    second != null && second.State == SingleTestState.Rejected;
                bool twoPrepared = second != null && second.State == SingleTestState.Prepared &&
                    first != null && first.State == SingleTestState.Rejected;
                Check(onePrepared || twoPrepared, "concurrent-one-wins");
                Check(device.Fills == 1 && device.Invokes == 0, "concurrent-single-fill");
            }
        }

        private static void PersistentConsumption()
        {
            string ledgerDirectory = Path.Combine(Path.GetTempPath(),
                "IM-Helper-SingleTest-" + Guid.NewGuid().ToString("N"));
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("persistent");
                var window = Window("persistent", 7);
                var store = new SingleTestFileLedger(ledgerDirectory);
                var firstDevice = new SyntheticSingleTestDevice(subject, window);
                var firstMachine = new SingleTestMachine(firstDevice, clock, Guid.NewGuid(),
                    TimeSpan.FromMilliseconds(20), store);
                Guid operation = Guid.NewGuid();
                SingleTestGrant grant = Issue(firstMachine, clock, operation, subject, window);
                Check(grant != null, "persistent-issue");
                Check(firstMachine.Prepare(grant, stop.Token).State == SingleTestState.Prepared,
                    "persistent-consume");

                var secondDevice = new SyntheticSingleTestDevice(subject, window);
                var secondMachine = new SingleTestMachine(secondDevice, clock, Guid.NewGuid(),
                    TimeSpan.FromMilliseconds(20), store);
                SingleTestOutcome oldGrant = secondMachine.Prepare(grant, stop.Token);
                Check(oldGrant.State == SingleTestState.Rejected &&
                    oldGrant.Block == SingleTestBlock.AlreadyConsumed, "persistent-old-grant");
                Check(secondDevice.Reads == 0 && secondDevice.Fills == 0, "persistent-no-access");
                Check(secondMachine.Issue(operation, subject, window,
                    clock.UtcNow.AddMinutes(1)) == null, "persistent-same-operation");
                Check(secondMachine.Issue(Guid.NewGuid(), subject, window,
                    clock.UtcNow.AddMinutes(1)) == null, "persistent-new-operation-same-binding");
            }
        }
    }
}
