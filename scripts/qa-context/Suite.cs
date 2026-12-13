using System;
using System.IO;
using System.Threading;
using IMHelper.App;
using IMHelper.Context;
using IMHelper.Replies;

namespace Acceptance
{
    internal static partial class Suite
    {
        const string Account = "qa-acct", Question = "周六开门吗", Answer = "十点开门";
        static readonly CancellationTokenSource Lifetime = new CancellationTokenSource();
        static int passed, failed, errors;
        static string root;
        static ContextBridge bridge;

        static int Main()
        {
            LocalCases();
            ExternalCases();
            SkillCases();
            ReplyCases();
            Console.WriteLine("SUMMARY pass={0} fail={1} error={2}", passed, failed, errors);
            Lifetime.Dispose();
            return errors > 0 ? 2 : failed > 0 ? 1 : 0;
        }

        static void Case(string id, string expected, Func<string> measure)
        {
            try
            {
                root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, id);
                bridge = new ContextBridge(root);
                string actual = measure();
                bool ok = actual == expected;
                if (ok) passed++; else failed++;
                Console.WriteLine("{0} {1} expected={2} actual={3}", id, ok ? "PASS" : "FAIL", expected, actual);
            }
            catch (Exception error)
            {
                errors++;
                Console.WriteLine("{0} ERROR expected={1} exception={2} at={3}", id, expected,
                    error.GetType().Name, error.TargetSite.Name);
            }
        }

        static string Rejection(Action action, string reason)
        {
            try { action(); return "accepted"; }
            catch (ContextError error) { return error.Message.Contains(reason) ? "rejected" : "other-reason"; }
        }

        static DesktopTurn Turn(string contact = "east", string account = Account, bool group = false)
        {
            var scope = new DesktopScope(account, contact, group, false, Lifetime.Token);
            return new DesktopTurn(scope, IntPtr.Zero, 1, null, Lifetime.Token, false) {
                Identity = new VerifiedIdentity("qa", account, contact, group, "member", 1, 1, 1, Lifetime.Token, () => true)
            };
        }

        static ReplyContext Supply(DesktopTurn turn, string text = Question)
        {
            var context = new ReplyContext { Messages = new[] { new ReplyMessage(true, text) } };
            bridge.Supply(turn, context);
            return context;
        }
    }
}
