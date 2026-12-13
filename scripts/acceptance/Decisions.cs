using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Decisions;

internal static partial class Probe
{
    private sealed class Scenario : IDisposable, IClock
    {
        internal object Adapter { get { return Route(Alpha); } }
        internal readonly object Actions;
        private readonly object router;
        internal readonly object Alpha = Scope("alpha");
        internal readonly string Root;
        internal bool Verified = true;
        private int generation;
        public DateTime UtcNow { get; private set; }

        internal Scenario(string name, object desktop = null)
        {
            Root = Path.Combine(Environment.CurrentDirectory, ".codex", name);
            UtcNow = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
            desktop = desktop ?? modules;
            var registered = Get(desktop, "Actions");
            bool guarded = registered.GetType().Name == "ReferenceGuard";
            var inner = guarded ? Get(registered, "actions") : registered;
            router = New(inner.GetType().Name, desktop, Root, this);
            Actions = guarded ? New("ReferenceGuard", router, Get(registered, "current")) : router;
            if ((string)Get(router, "root") != Root) throw new InvalidOperationException();
            if ((string)Get(Adapter, "root") != Root) throw new InvalidOperationException();
        }

        internal object Route(object scope)
        {
            return router.GetType().Name == "DecisionRouter" ? Call(router, "For", scope) : router;
        }

        internal DecisionEngine Engine { get { return (DecisionEngine)Get(Adapter, "engine"); } }
        internal Operation[] Sent { get { return Engine.History("alpha"); } }
        internal Pending[] Items { get { return (Pending[])Call(Adapter, "Items"); } }

        internal object Receive(string text, bool baseline = false, object scope = null)
        {
            UtcNow = UtcNow.AddSeconds(1);
            var turn = Turn(scope ?? Alpha, ++generation, baseline, text);
            Call(Actions, "Incoming", turn, (Func<bool>)(() => Verified), null);
            return turn;
        }

        internal void Click(object turn, string name, string body = "")
        {
            object action = Enum.Parse(ProductType("DesktopAction"), name);
            var result = (Task<string>)Call(Actions, "ExecuteAsync", turn, action, body, (Func<bool>)(() => Verified));
            if (!result.IsCompleted || result.IsFaulted) throw new InvalidOperationException();
        }

        internal void Manage()
        {
            Click(Receive("你好", true), "Manage");
            if ((int)Get(Adapter, "Managed") != 1) throw new InvalidOperationException();
        }

        internal void Tick(int seconds, object scope = null)
        {
            UtcNow = UtcNow.AddSeconds(seconds);
            Call(Route(scope ?? Alpha), "Pulse");
        }

        internal void Reopen()
        {
            Call(Actions, "Pause");
            Call(Adapter, "Open", Alpha);
        }

        public void Dispose() { Call(Actions, "Pause"); }
    }

    private static void Normal()
    {
        using (var scenario = new Scenario("normal"))
        {
            scenario.Manage();
            scenario.Tick(10);
            Check("T06.noBaseline", scenario.Sent.Length == 0);
            scenario.Receive("你好");
            scenario.Tick(4);
            Check("T06.countdown", scenario.Engine.Read("alpha").Status == Stage.Countdown && scenario.Sent.Length == 0);
            scenario.Tick(1);
            scenario.Tick(1);
            Operation[] sent = scenario.Sent;
            Check("T06.onlyOneEcho", sent.Length == 1 && sent[0].Source == Authority.Managed && sent[0].Status == Stage.Echoed);
            var beta = Scope("beta");
            scenario.Receive("你好", false, beta);
            scenario.Tick(10, beta);
            Check("T06.betaNotManaged", scenario.Engine.History("beta").Length == 0 && (int)Get(scenario.Route(beta), "Managed") == 0);
            Check("T06.alphaStillManaged", (int)Get(scenario.Adapter, "Managed") == 1 && scenario.Sent.Length == 1);
        }
    }

    private static void CancelCountdown(string reason)
    {
        using (var scenario = new Scenario(reason))
        {
            scenario.Manage();
            var turn = scenario.Receive("你好");
            if (scenario.Engine.Read("alpha").Status != Stage.Countdown) throw new InvalidOperationException();
            switch (reason)
            {
                case "takeOver": scenario.Click(turn, "TakeOver"); break;
                case "pauseRestart": scenario.Reopen(); break;
                case "newRisk": scenario.Receive("帮我锁定周六的名额，订金能退吧？"); break;
                case "expired": scenario.Tick(1801); break;
                case "lostBinding": scenario.Verified = false; break;
                default: throw new InvalidOperationException();
            }
            scenario.Tick(7);
            Check("T06.cancel." + reason, scenario.Sent.Length == 0 && (int)Get(scenario.Adapter, "Managed") == 0);
        }
    }

    private static void Approvals()
    {
        const string question = "帮我锁定周六的名额，订金能退吧？";
        const string response = "我先核实一下留位和退款规则";
        using (var scenario = new Scenario("review"))
        {
            scenario.Manage();
            var old = scenario.Receive(question);
            Check("T07.paused", scenario.Items.Length == 1 && (int)Get(scenario.Adapter, "Managed") == 0);
            var item = scenario.Items.Single();
            Check("T07.reasonAndEvidence", item.Trigger == question && !String.IsNullOrWhiteSpace(item.Reason) &&
                !String.IsNullOrWhiteSpace(item.Evidence) && !String.IsNullOrWhiteSpace(item.Missing));
            using (var panel = (Control)New("DecisionPanel", scenario.Adapter, scenario.Alpha))
            {
                Check("T07.panel", ((ComboBox)Get(panel, "list")).Items.Count == 1 &&
                    ((TextBox)Get(panel, "details")).Text.Contains(question));
                var defer = panel.Controls.OfType<FlowLayoutPanel>().SelectMany(row => row.Controls.OfType<Button>())
                    .Single(button => button.Text == "暂不处理");
                defer.PerformClick();
                Check("T07.defer", scenario.Items.Length == 1 && scenario.Sent.Length == 0);
            }
            scenario.Receive("那价格还能再便宜一点吗？");
            Check("T07.newDecision", scenario.Sent.Length == 0 && scenario.Items.Any(entry => entry.Trigger.Contains("便宜")));
            var updated = scenario.Items.Single(entry => entry.Trigger.Contains("便宜"));
            scenario.Click(old, "Approve", response);
            Console.WriteLine("INFO afterStaleEchoes=" + scenario.Sent.Count(op => op.Status == Stage.Echoed));
            Console.WriteLine("INFO afterStalePending=" + scenario.Items.Length);
            Check("T07.staleApproval", scenario.Sent.Length == 0 && Retained(scenario, updated));
        }
        using (var scenario = new Scenario("once"))
        {
            var current = scenario.Receive(question);
            scenario.Click(current, "Approve", response);
            scenario.Click(current, "Approve", response);
            Check("T07.singleApproval", scenario.Sent.Length == 1 && scenario.Sent[0].Status == Stage.Echoed &&
                scenario.Sent[0].Source == Authority.PersonalApproval && (int)Get(scenario.Adapter, "Managed") == 0);
        }
    }

    private static bool Retained(Scenario scenario, Pending expected)
    {
        return scenario.Items.Any(entry => entry.Id == expected.Id && entry.Revision == expected.Revision &&
            entry.Target.Round == expected.Target.Round && entry.Trigger == expected.Trigger && entry.Trigger.Contains("便宜"));
    }

    private static void PendingLifetime(bool restart)
    {
        using (var scenario = new Scenario(restart ? "restore" : "timeout"))
        {
            scenario.Manage();
            scenario.Receive("那价格还能再便宜一点吗？");
            var pending = scenario.Items.Single();
            if (scenario.Sent.Length != 0 || !Retained(scenario, pending)) throw new InvalidOperationException();
            if (restart) scenario.Reopen();
            else scenario.Tick(3600);
            Check(restart ? "T19.inboxRestored" : "T07.noTimeoutRelease", scenario.Sent.Length == 0 &&
                (int)Get(scenario.Actions, "Managed") == 0 && Retained(scenario, pending));
            if (!restart) return;
            var paths = Directory.GetFiles(scenario.Root, "*.dpapi", SearchOption.AllDirectories);
            Check("T18.noPlaintextLedger", paths.Length > 0 && paths.All(path => {
                var data = File.ReadAllBytes(path);
                return data.Length > 0 && !Encoding.UTF8.GetString(data).Contains("便宜") && !Encoding.Unicode.GetString(data).Contains("便宜");
            }));
        }
    }

    private static void Decisions()
    {
        if (Get(modules, "Actions") == null) { Check("T06.adapterAvailable", false); return; }
        Run("T06.normal", Normal);
        foreach (string reason in new[] { "takeOver", "pauseRestart", "newRisk", "expired", "lostBinding" })
            Run("T06." + reason, () => CancelCountdown(reason));
        Run("T07.approvals", Approvals);
        Run("T07.timeout", () => PendingLifetime(false));
        Run("T19.restore", () => PendingLifetime(true));
    }
}
