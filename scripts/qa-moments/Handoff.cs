using System;
using System.Threading;
using IMHelper.App;
using IMHelper.Moments;

public static partial class Replay
{
    sealed class ScreenStub : IFeedWindow
    {
        internal string Trace = "";
        internal Action DuringRead = delegate { };
        internal Action DuringNext = delegate { };
        internal bool Allowed;
        int page;

        public void Prepare(bool allowActions, Action check) { Trace += "P"; Allowed = allowActions; check(); }
        public Entry[] Read()
        {
            Trace += "R";
            DuringRead();
            return page == 0 ? new[] { Item("head"), Item("tail") } : new[] { Item("tail"), Base };
        }
        public bool Next() { Trace += "N"; DuringNext(); return ++page == 1; }
        public void Release() { Trace += "L"; }
    }

    static void Handoff()
    {
        uint sample = unchecked((uint)Environment.TickCount - 60000u);
        var gate = new DesktopGate(() => sample);
        using (var life = new CancellationTokenSource())
        {
            var token = life.Token;
            var book = Start(Noon);
            book.Rules.Idle = true;
            Action<ScreenStub, int> run = (window, step) => {
                var poll = new Poll(gate, token, book, Noon.AddMinutes(step));
                poll.Run(window);
                poll.Apply(book);
            };
            var trace = new ScreenStub();
            using (var held = gate.TryEnter(DesktopPriority.Confirm, token))
            {
                run(trace, 1);
                Check("T17.occupied", held != null && held.Valid && trace.Trace == "" && book.Complete == Noon);
            }
            var busy = new DesktopGate(() => unchecked((uint)Environment.TickCount - 10000u));
            new Poll(busy, token, book, Noon).Run(trace);
            Check("T17.notIdle", trace.Trace == "");
            trace.DuringRead = () => sample++;
            run(trace, 2);
            Check("T17.input", trace.Trace == "PR" && gate.Idle && book.Posts.Count == 0 &&
                book.Status.Contains("已让出"), trace.Trace + " " + book.Status);
            bool exclusive = false;
            trace = new ScreenStub { DuringRead = () => {
                using (var urgent = gate.TryEnter(DesktopPriority.Confirm, token)) exclusive = urgent == null;
            } };
            run(trace, 3);
            using (var after = gate.TryEnter(DesktopPriority.Confirm, token))
                Check("T17.confirm", exclusive && after != null && after.Valid && trace.Trace == "PR" &&
                    book.Status.Contains("已让出"), trace.Trace + " " + book.Status);
            trace = new ScreenStub { DuringNext = () => sample++ };
            run(trace, 4);
            Check("T17.takeover", trace.Trace == "PRN" && book.Complete == Noon && book.Posts.Count == 2 &&
                book.TakeNotice(Noon.AddMinutes(4)) == null && gate.Idle, trace.Trace + " " + book.Status);
            trace = new ScreenStub();
            run(trace, 5);
            Check("T17.resume", trace.Allowed && trace.Trace == "PRNRL" && book.Posts.Count == 2 &&
                book.Complete == Noon.AddMinutes(5), trace.Trace);
            book = Start(Noon);
            trace = new ScreenStub();
            run(trace, 6);
            Check("T17.readOnly", !trace.Allowed && trace.Trace == "PRL" && book.Complete == Noon, trace.Trace);
            trace = new ScreenStub { DuringRead = life.Cancel };
            run(trace, 7);
            Check("T17.cancel", trace.Trace == "PR" && gate.Idle && book.Status.Contains("已让出"), trace.Trace);
        }
    }
}
