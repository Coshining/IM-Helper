using System;
using System.Diagnostics;
using System.IO;

namespace IMHelper.Learning
{
    internal static class Environment
    {
        internal const string UserName = "synthetic-actor";
        internal const string NewLine = "\r\n";
    }

    internal enum DataProtectionScope { CurrentUser }

    internal static class ProtectedData
    {
        internal static byte[] Protect(byte[] data, byte[] entropy, DataProtectionScope scope) { return data; }
        internal static byte[] Unprotect(byte[] data, byte[] entropy, DataProtectionScope scope) { return data; }
    }

    internal static partial class Probe
    {
        static string root;
        static int checks, failed;

        static Workflow Open(string scope, string contact = "Peer")
        {
            return new Workflow(new Journal(Path.Combine(root, scope), Path.Combine(root, "audit"), "QAAccount", contact));
        }

        static void Check(string id, bool ok, string evidence)
        {
            checks++;
            if (!ok) failed++;
            Console.WriteLine("{0} {1} {2}", ok ? "PASS" : "FAIL", id, evidence);
        }

        static bool Blocked(Action action, string reason)
        {
            try { action(); }
            catch (InvalidOperationException error)
            {
                if (!error.Message.Contains(reason)) throw;
                return true;
            }
            return false;
        }

        static int Main(string[] args)
        {
            try
            {
                root = args[0];
                Console.WriteLine("PHASE {0} pid={1} CLR={2}", args[1], Process.GetCurrentProcess().Id, System.Environment.Version);
                switch (args[1])
                {
                    case "import": ImportCases(); break;
                    case "submit": SubmitCases(); break;
                    case "resume": ResumeCases(); break;
                    case "version": VersionCases(); break;
                    case "cleanup": CleanupCases(); break;
                    case "phone": PhoneCases(); break;
                    default: throw new ArgumentException();
                }
                Console.WriteLine("SUMMARY {0} checks={1} failed={2}", args[1], checks, failed);
                return failed == 0 ? 0 : 2;
            }
            catch (Exception error)
            {
                Console.WriteLine("ERROR {0} {1}", error.GetType().Name, error.StackTrace);
                return 1;
            }
        }
    }
}
