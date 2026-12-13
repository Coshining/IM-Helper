using System;
using System.Threading;
using IMHelper.Decisions;
using IMHelper.WeixinDevice;

namespace IMHelper.App
{
    internal sealed partial class HostRounds : IDisposable
    {
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly DesktopModules modules;
        private readonly DesktopHost left, right;
        private Reading main, chat;
        private static int passed, failed;

        private HostRounds(string name)
        {
            Trace.Start(name);
            var device = new Device();
            modules = new DesktopModules { WriteDriver = device };
            modules.Observed += Trace.Publish;
            var scope = new DesktopScope("account", "peer", false, false, stop.Token);
#if CONTINUITY
            ConnectMemory(scope);
#endif
            var first = new VerifiedChat(scope, () => main);
            var second = new VerifiedChat(scope, () => chat);
            device.Readers.Add(new IntPtr(11), first);
            device.Readers.Add(new IntPtr(22), second);
            left = new DesktopHost(modules, scope, first);
            right = new DesktopHost(modules, scope, second);
        }

        private static Reading Frame(int window, long round, long position, bool trusted)
        {
            return new Reading {
                Window = new IntPtr(window), ProcessStart = 800, Continuous = true, Unanswered = true,
                AbsolutePositionVerified = trusted, WriteAllowed = true, AutoAllowed = true,
                Target = new Stamp("account", "peer", round, round, window, 1, 1),
                Rows = new[] { new Message(position, "peer", "same", Mark.Plain) },
                Received = DateTime.UtcNow.AddSeconds(-1)
            };
        }

        private void Both(long position, bool trusted, bool split, bool reversed)
        {
            main = Frame(11, position, position, trusted);
            chat = Frame(22, position + (split ? 100 : 0), position, trusted);
            if (reversed) { right.Poll(); left.Poll(); }
            else { left.Poll(); right.Poll(); }
            left.Poll(); right.Poll();
        }

        private void Expect(string name, int published, int live, int feed, int acceptedLive, int owners)
        {
            int count = (left.Pane.Owner ? 1 : 0) + (right.Pane.Owner ? 1 : 0);
            bool previews = left.Pane.Current != null && right.Pane.Current != null &&
                left.Pane.Current.Verified && right.Pane.Current.Verified;
            bool ok = previews && count == owners && Trace.Published == published && Trace.Live == live &&
                Trace.Calls == feed && Trace.Observed == feed && Trace.Accepted == feed && Trace.AcceptedLive == acceptedLive;
            if (ok) passed++; else failed++;
            Console.WriteLine("{0} {1} {2} owners={3} previews={4}", ok ? "PASS" : "FAIL", name, Trace.Counts(), count, previews);
        }

        private void Trusted(bool split, bool reversed)
        {
            string name = split ? "split" : "shared";
            name += reversed ? ".right" : ".left";
            Both(10, true, split, reversed);
            Expect(name + ".baseline", 1, 0, 1, 0, 1);
            Both(11, true, split, reversed);
            Expect(name + ".sameAnchor", 2, 1, 2, 1, 1);
            Both(12, true, split, reversed);
            Expect(name + ".sameTextNextAnchor", 3, 2, 3, 2, 1);
#if CONTINUITY
            CheckMemory(name, 3, 2);
#endif
        }

        private void Untrusted()
        {
            Both(10, false, true, false);
            Both(11, false, true, false);
            Expect("untrusted", 4, 0, 0, 0, 0);
            Both(12, true, false, false);
            Expect("trustRestoredBaseline", 5, 0, 1, 0, 1);
            Both(13, true, false, false);
            Expect("trustRestoredLive", 6, 1, 2, 1, 1);
#if CONTINUITY
            CheckRestored("restoreSameText", 6);
#endif
        }

        private void BaselineRace()
        {
            main = Frame(11, 10, 10, true);
            left.Poll();
            chat = Frame(22, 11, 11, true);
            right.Poll();
            main = Frame(11, 11, 11, true);
            left.Poll();
            Expect("baselineFirst", 2, 1, 2, 1, 1);
#if CONTINUITY
            CheckMemory("baselineFirst", 2, 1);
#endif
        }

        private void Alternate()
        {
            Both(10, true, true, false);
            Both(11, true, true, true);
            Expect("alternate.first", 2, 1, 2, 1, 1);
            Both(12, true, true, false);
            Expect("alternate.second", 3, 2, 3, 2, 1);
#if CONTINUITY
            CheckMemory("alternate", 3, 2);
#endif
#if TITLE
            CheckOrder("verified", true);
#endif
        }

        private static int Main()
        {
            try
            {
                foreach (bool split in new[] { false, true })
                    foreach (bool reversed in new[] { false, true })
                        using (var test = new HostRounds("case" + split + reversed)) test.Trusted(split, reversed);
                using (var test = new HostRounds("untrusted")) test.Untrusted();
                using (var test = new HostRounds("race")) test.BaselineRace();
                using (var test = new HostRounds("alternate")) test.Alternate();
                Console.WriteLine("hostRounds pass={0} fail={1}", passed, failed);
#if CONTINUITY
                using (var test = new HostRounds("restart")) test.Restart();
                using (var test = new HostRounds("single")) test.RestoreSingle();
                Console.WriteLine("continuity pass={0} fail={1}", memoryPass, memoryFail);
#if TITLE
                if (!RunTitles()) return 2;
#endif
                if (memoryFail != 0) return 2;
#endif
                return failed == 0 ? 0 : 2;
            }
            catch (Exception error)
            {
                Console.WriteLine("harness_error type=" + error.GetType().Name + " at=" + error.StackTrace);
                return 1;
            }
        }

        public void Dispose()
        {
            left.Dispose(); right.Dispose(); modules.Actions.Pause(); stop.Dispose();
        }
    }
}
