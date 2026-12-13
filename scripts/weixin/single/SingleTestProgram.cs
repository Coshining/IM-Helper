#if SINGLE_OFFLINE
using System;
using System.IO;
using System.Threading.Tasks;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal static partial class SingleTestSuite
    {
        private static int checks;

        private static void Check(bool value)
        {
            checks++;
            if (!value) throw new InvalidOperationException();
        }

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2)
                {
                    using (var device = new SyntheticSingleTestDevice())
                    {
                        device.Window = SyntheticSingleTestDevice.Binding(Int32.Parse(args[1]));
                        var worker = new SingleTestMachine(device, Guid.ParseExact(args[0], "N"));
                        return worker.Issue(Guid.NewGuid(), device.Select()) == null ? 3 : 0;
                    }
                }
                Check(args.Length == 0);
                Ledger();
                Race();
                Refusals();
                Echoes();
                Console.WriteLine("synthetic assertions passed: " + checks);
                return 0;
            }
            catch (Exception)
            {
                Console.WriteLine("synthetic failure at check: " + checks);
                return 1;
            }
        }

        private static void Ledger()
        {
            using (var device = new SyntheticSingleTestDevice())
            {
                var machine = new SingleTestMachine(device, device.Sandbox);
                var grant = machine.Issue(Guid.NewGuid(), device.Select());
                Check(grant != null && device.Foregrounds == 0);
                var directory = new SingleTestFileLedger(device.Sandbox).DirectoryPath;
                byte[] bytes = File.ReadAllBytes(Path.Combine(directory, "consumed.marker"));
                Check(bytes.Length == 1 && bytes[0] == 0);
                Check(machine.Issue(Guid.NewGuid(), device.Select()) == null);
                var restart = new SingleTestMachine(device, device.Sandbox);
                Check(restart.Issue(grant.Operation, device.Select()) == null);
                device.Window = SyntheticSingleTestDevice.Binding(handle: 77);
                Check(restart.Issue(Guid.NewGuid(), device.Select()) == null);
                Check(restart.Prepare(grant) == SingleTestState.Rejected);
                machine.Cancel(grant.Operation);
                Check(machine.Prepare(grant) == SingleTestState.Rejected && device.Foregrounds == 0);
            }
            foreach (var content in new[] { new byte[0], new byte[] { 91 }, new byte[] { 0, 1, 2 } })
            using (var device = new SyntheticSingleTestDevice())
            {
                var directory = new SingleTestFileLedger(device.Sandbox).DirectoryPath;
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "consumed.marker");
                File.WriteAllBytes(path, content);
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Check(new SingleTestMachine(device, device.Sandbox).Issue(Guid.NewGuid(), device.Select()) == null);
                Check(new SingleTestMachine(device, device.Sandbox).Issue(Guid.NewGuid(), device.Select()) == null);
                Check(new FileInfo(path).Length == content.Length && device.Foregrounds == 0);
            }
            using (var device = new SyntheticSingleTestDevice())
            {
                File.WriteAllBytes(new SingleTestFileLedger(device.Sandbox).DirectoryPath, new byte[0]);
                Check(new SingleTestMachine(device, device.Sandbox).Issue(Guid.NewGuid(), device.Select()) == null);
                Check(device.Foregrounds == 0);
            }
        }

        private static void Race()
        {
            using (var device = new SyntheticSingleTestDevice())
            {
                var machine = new SingleTestMachine(device, device.Sandbox);
                var grant = machine.Issue(Guid.NewGuid(), device.Select());
                var forged = new SingleTestGrant(grant.Operation);
                Check(machine.Prepare(forged) == SingleTestState.Rejected && device.Foregrounds == 0);
                int prepared = 0, succeeded = 0;
                Parallel.For(0, 12, index => {
                    if (machine.Prepare(grant) == SingleTestState.Prepared)
                        System.Threading.Interlocked.Increment(ref prepared);
                });
                Check(prepared == 1 && device.Fills == 1 && device.Invokes == 0 && !device.Saved());
                Check(device.Draft == "【IM-Helper 实机测试】这是一条验证发送与回显的测试消息，请忽略。");
                Check(machine.CommitAsync(forged).Result == SingleTestState.Rejected);
                Parallel.For(0, 12, index => {
                    if (machine.CommitAsync(grant).Result == SingleTestState.Succeeded)
                        System.Threading.Interlocked.Increment(ref succeeded);
                });
                Check(succeeded == 1 && device.Invokes == 1 && device.Observes == 1 && !device.Saved());
                Check(machine.Prepare(grant) == SingleTestState.Rejected);
            }
        }
    }
}
#endif
