using System;
using System.Linq;

internal static class ReadOnlyChecks
{
    private static int passed;
    private static int failed;

    internal static void Check(string id, bool ok, string evidence)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine("{0} {1} {2}", ok ? "PASS" : "FAIL", id, evidence);
    }

    internal static Snapshot View(string title, params string[] rows)
    {
        return new Snapshot(title, rows.Select(text => new Bubble(false, text)).ToArray());
    }

    private static void Feed(Timeline state, params Snapshot[] views)
    {
        foreach (var snapshot in views)
            if (!state.Accept(state.Generation, snapshot)) throw new InvalidOperationException();
    }

    private static void Delta(string id, int expected, bool baseline, params Snapshot[] views)
    {
        var state = new Timeline();
        Feed(state, views);
        Check(id, state.Added == expected && state.Baseline == baseline && state.Current == views.Last(),
            String.Format("expected={0}/{1} actual={2}/{3} count={4}", expected, baseline,
                state.Added, state.Baseline, state.Current.Rows.Length));
    }

    private static void Counts()
    {
        var one = View("A", "x");
        var pair = View("A", "x", "x");
        var page = View("A", "x", "y");
        var empty = View("A");
        Delta("T08.first", 0, true, pair);
        Delta("T08.append", 1, false, one, pair);
        Delta("T08.rescan", 0, false, pair, View("A", "x", "x"));
        Delta("T08.direction", 1, false, one, new Snapshot("A", one.Rows[0], new Bubble(true, "x")));
        Delta("T08.shift", 1, false, page, View("A", "y", "z"));
        Delta("T08.gap", 0, true, page, View("A", "z"));
        Delta("T08.emptyRecovery", 0, true, page, empty, page);
        Delta("T08.scrollReturn", 0, true, page, View("A", "p", "x"), page);
        Delta("T08.clippedReturn", 0, true, page, one, page);
        Delta("T08.rename", 0, true, page, View("B", "x", "y"));
        Delta("T08.restartBaseline", 0, true, page);
    }

    private static void Binding()
    {
        var state = new Timeline();
        var first = View("A", "x");
        var second = View("B", "x", "y");
        Feed(state, first, second);
        Check("T02.switch", state.Baseline && state.Added == 0 && state.Generation == 1 &&
            !state.Accept(0, first) && state.Current == second, "generation=" + state.Generation);
        state.Reset();
        Check("T02.interrupt", state.Current == null && !state.Accept(1, second), "generation=" + state.Generation);
        Feed(state, second);
        Check("T02.restore", state.Baseline && state.Added == 0, "added=" + state.Added);
        Check("T02.blank", !state.Accept(state.Generation, View(" ")) && state.Current == null,
            "generation=" + state.Generation);

        var sameName = new Timeline();
        Feed(sameName, first, View("A", "x", "y"));
        Check("T02.namesake", sameName.Generation > 0 && sameName.Baseline && sameName.Added == 0,
            "expected=rebind actualGeneration=" + sameName.Generation + " added=" + sameName.Added);
    }

    [STAThread]
    private static int Main()
    {
        try
        {
            Counts();
            Binding();
            WindowChecks.Run();
            Console.WriteLine("summary pass={0} fail={1}", passed, failed);
            return failed == 0 ? 0 : 2;
        }
        catch (Exception error)
        {
            Console.WriteLine("harness_error type={0} at={1}", error.GetType().Name, error.StackTrace);
            return 1;
        }
    }
}
