using System;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal static partial class SingleTestSuite
    {
        private sealed class TestClock : ISingleTestClock
        {
            public DateTime UtcNow { get; set; }
        }

        private sealed class SingleTestMemoryStore : ISingleTestConsumptionStore
        {
            private bool consumed;

            public bool IsConsumed()
            {
                lock (this) return consumed;
            }

            public bool TryConsume()
            {
                lock (this)
                {
                    if (consumed) return false;
                    consumed = true;
                    return true;
                }
            }
        }

        private static readonly DateTime BaseUtc =
            new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);

        private static void Check(bool passed, string code)
        {
            if (!passed) throw new InvalidOperationException(code);
        }

        private static SingleTestSubject Subject(string suffix)
        {
            return new SingleTestSubject(SingleTestChatKind.FileTransferAssistant,
                SingleTestFingerprint.Text("synthetic-account-" + suffix),
                SingleTestFingerprint.Text("synthetic-session-" + suffix),
                SingleTestFingerprint.Text("synthetic-chat-" + suffix));
        }

        private static SingleTestWindow Window(string suffix, long focusGeneration)
        {
            return new SingleTestWindow(SingleTestFingerprint.Text("synthetic-binding-" + suffix),
                focusGeneration, true);
        }

        private static SingleTestMachine NewMachine(ISingleTestDevice device, TestClock clock,
            TimeSpan echoTimeout)
        {
            return new SingleTestMachine(device, clock, Guid.NewGuid(), echoTimeout,
                new SingleTestMemoryStore());
        }

        private static SingleTestGrant Issue(SingleTestMachine machine, TestClock clock,
            Guid operation, SingleTestSubject subject, SingleTestWindow window)
        {
            return machine.Issue(operation, subject, window, clock.UtcNow.AddMinutes(1));
        }

        private static SingleTestEcho Echo(SingleTestSubject subject, SingleTestWindow window,
            SingleTestEchoKind kind, long position, bool fromSelf, bool unique, string bodyDigest)
        {
            return new SingleTestEcho(subject, window, kind, position, fromSelf, unique, bodyDigest);
        }

        private static SingleTestEcho SuccessEcho(SingleTestSubject subject, SingleTestWindow window,
            long tailPosition)
        {
            return Echo(subject, window, SingleTestEchoKind.NewSelfBubble, tailPosition + 1,
                true, true, SingleTestText.Fixed.Digest);
        }

        private static int Main()
        {
            try
            {
                Positive();
                Negative();
                Console.WriteLine("single-test authorization + echo synthetic pass");
                return 0;
            }
            catch (Exception failure)
            {
                Console.WriteLine("failed: " + failure.GetType().Name + " " + failure.Message);
                return 1;
            }
        }

        private static void Positive()
        {
            using (var stop = new CancellationTokenSource())
            {
                var clock = new TestClock { UtcNow = BaseUtc };
                var subject = Subject("positive");
                var window = Window("positive", 7);
                var device = new SyntheticSingleTestDevice(subject, window);
                device.Echo = SuccessEcho(subject, window, device.TailPosition);
                var machine = NewMachine(device, clock, TimeSpan.FromMilliseconds(40));
                Guid operation = Guid.NewGuid();
                SingleTestGrant grant = Issue(machine, clock, operation, subject, window);

                Check(grant != null && grant.Id == operation, "issue");
                SingleTestOutcome prepared = machine.Prepare(grant, stop.Token);
                Check(prepared.State == SingleTestState.Prepared && prepared.Consumed, "prepare");
                Check(device.Fills == 1 && device.Invokes == 0 && device.Reads >= 2, "prepare-action-count");

                SingleTestOutcome committed = machine.CommitAsync(grant, stop.Token).Result;
                Check(committed.State == SingleTestState.Succeeded && committed.Success, "commit");
                Check(device.Invokes == 1 && committed.Echo != null && committed.Echo.Position == 11, "echo");
                Check(machine.Prepare(grant, stop.Token).State == SingleTestState.Rejected, "prepare-duplicate");
                Check(machine.CommitAsync(grant, stop.Token).Result.State == SingleTestState.Rejected,
                    "commit-duplicate");
                Check(device.Fills == 1 && device.Invokes == 1, "single-use");
            }
        }
    }
}
