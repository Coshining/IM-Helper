using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using IMHelper.Decisions;

internal static partial class Probe
{
    private static void Set(object owner, string name, object value)
    {
        owner.GetType().GetProperty(name, Instance).SetValue(owner, value, null);
    }

    private sealed class Evidence
    {
        private object reading;
        private const string Prefix = "IMHelper.WeixinDevice.";
        private readonly object scope = Scope("alpha", false);
        private readonly object observer;
        internal readonly object Driver;

        internal Evidence()
        {
            Expression<Func<object>> next = () => reading;
            var read = Expression.Lambda(Expression.Convert(next.Body, ProductType(Prefix + "Reading"))).Compile();
            observer = New(Prefix + "VerifiedChat", scope, read);
            Driver = New(Prefix + "WriteDriver", (object)null);
            Driver.GetType().GetField("session", Instance).SetValue(Driver, observer);
            if (Get(Driver, "device") != null) throw new InvalidOperationException();
        }

        internal object Receive(Scenario scenario, int round, string text, bool absolute = true)
        {
            var rows = Array.CreateInstance(ProductType(Prefix + "Message"), 1);
            rows.SetValue(New(Prefix + "Message", (long)round, "alpha", text,
                Enum.Parse(ProductType(Prefix + "Mark"), "Plain"), null, null), 0);
            reading = New(Prefix + "Reading");
            Set(reading, "Target", new Stamp("qa-local", "alpha", round, round, 1, 1, 1));
            Set(reading, "Window", new IntPtr(99));
            Set(reading, "ProcessStart", 1L);
            Set(reading, "InputId", "synthetic");
            Set(reading, "Rows", rows);
            Set(reading, "Received", scenario.UtcNow);
            Set(reading, "AbsolutePositionVerified", absolute);
            foreach (var flag in new[] { "Continuous", "Unanswered", "WriteAllowed", "AutoAllowed" }) Set(reading, flag, true);
            var chat = Get(observer, "Current");
            var turn = New("DesktopTurn", scope, Get(chat, "Window"), Get(chat, "Generation"), Get(chat, "View"),
                Lifetime.Token, Get(chat, "Baseline"));
            Set(turn, "Identity", Get(chat, "Identity"));
            object inspected = Call(Driver, "Inspect", turn);
            if (!(bool)Get(turn, "Verified") || inspected == null) throw new InvalidOperationException();
            long position = (long)Get(Get(turn, "Identity"), "SourcePosition");
            var incoming = (Incoming)Get(inspected, "Round");
            bool expectedBaseline = !absolute || round == 1;
            Check("T07." + (absolute ? "trusted" : "unanchored") + "Position" + round,
                position == (absolute ? round : 0) && (bool)Get(turn, "Baseline") == expectedBaseline &&
                incoming.Origin == (expectedBaseline ? Origin.Baseline : Origin.Live) &&
                (bool)Get(inspected, "Authorized") == absolute && (bool)Get(inspected, "W3") == absolute &&
                (bool)Get(inspected, "W4") == absolute);
            Call(scenario.Actions, "Incoming", turn, (Func<bool>)(() => true), null);
            return turn;
        }

        internal void Verify(Scenario scenario, bool absolute)
        {
            if (!absolute)
            {
                Receive(scenario, 1, "你好", false);
                var blocked = Receive(scenario, 2, "帮我留位，订金能退吧？", false);
                var route = scenario.Route(scope);
                foreach (var name in new[] { "Manage", "Approve", "Confirm" })
                {
                    var action = Enum.Parse(ProductType("DesktopAction"), name);
                    string reason = (string)Call(scenario.Actions, "BlockReason", blocked, action);
                    Check("T07.unanchoredDenied." + name, !String.IsNullOrWhiteSpace(reason));
                }
                Check("T07.unanchoredNoEngine", Get(route, "engine") == null && (int)Get(scenario.Actions, "Pending") == 0 &&
                    (int)Get(scenario.Actions, "Managed") == 0);
                Call(observer, "Dispose");
                return;
            }
            Receive(scenario, 1, "你好");
            var old = Receive(scenario, 2, "帮我留位，订金能退吧？");
            var adapter = scenario.Route(scope);
            var engine = (DecisionEngine)Get(adapter, "engine");
            if (engine == null) { Check("T07.trustedEngine", false); Call(observer, "Dispose"); return; }
            Check("T07.trustedPending", engine.Inbox().Length == 1);
            var current = Receive(scenario, 3, "那价格还能再便宜一点吗？");
            var updated = engine.Inbox().Single(item => item.Trigger.Contains("便宜"));
            Check("T07.trustedSameWindow", (IntPtr)Get(old, "Window") == (IntPtr)Get(current, "Window") &&
                !(bool)Get(old, "Verified") && (bool)Get(current, "Verified") && Call(Driver, "Inspect", old) == null);
            scenario.Click(old, "Approve", "我会核实");
            Check("T07.trustedOldRejected", engine.History("alpha").Length == 0 &&
                engine.Inbox().Any(item => item.Id == updated.Id && item.Revision == updated.Revision && item.Trigger == updated.Trigger));
            Call(observer, "Dispose");
        }
    }

    private static void Trusted(bool absolute)
    {
        var desktop = New("DesktopModules");
        var fixture = new Evidence();
        Set(desktop, "WriteDriver", fixture.Driver);
        using (var scenario = new Scenario(absolute ? "trusted" : "unanchored", desktop)) fixture.Verify(scenario, absolute);
    }

    private static void WindowGate()
    {
        var method = ProductType("AssistantTarget").GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(item => item.Name == "Valid" && item.GetParameters().Length == 3);
        using (var revoked = new CancellationTokenSource())
        {
            var window = new IntPtr(99);
            string name = "文件传输助手";
            var scope = New("DesktopScope", "qa-local", name, false, false, Lifetime.Token, window);
            var identity = New("VerifiedIdentity", "weixin", "qa-local", name, false, null, 1L, 1L, 1L,
                revoked.Token, (Func<bool>)(() => true));
            var frame = New("ObservedChat", Get(Turn(scope, 1, false, "你好"), "View"), window, 1, false, identity);
            Func<Func<IntPtr>, bool> valid = foreground => (bool)method.Invoke(null, new object[] { scope, frame, foreground });
            Check("focus.stable", valid(() => window));
            Check("focus.different", !valid(() => new IntPtr(100)));
            int reads = 0;
            Check("focus.changedDuringRecheck", !valid(() => ++reads == 1 ? window : IntPtr.Zero) && reads == 2);
            revoked.Cancel();
            Check("focus.revoked", !valid(() => window));
        }
    }
}
