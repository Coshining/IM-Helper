#if DECISION_CHECKS && IMHELPER_APP
using System;
using System.IO;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private static DesktopTurn Sample(DesktopScope scope, int generation, string text)
        {
            return new DesktopTurn(scope, IntPtr.Zero, generation,
                new global::Snapshot(scope.Contact, new Bubble(false, text)), scope.Stop, generation == 1);
        }

        private static void DesktopCases(string directory)
        {
            var modules = new DesktopModules();
            Expect(modules.Actions != null && modules.Pages.ContainsKey("审批与托管"), "注册桌面决策入口");
            var clock = new Clock();
            var adapter = new DesktopAdapter(modules, Path.Combine(directory, "desktop"), clock);
            using (var stop = new CancellationTokenSource())
            {
                var unverified = new DesktopScope("offline", "local", false, false, stop.Token);
                var unknown = Sample(unverified, 1, "你好");
                Expect(adapter.BlockReason(unknown, DesktopAction.Confirm) != null &&
                    adapter.BlockReason(unknown, DesktopAction.Manage) != null, "默认拒绝未核验对象");
                var demo = new DesktopScope("offline", "local", false, true, stop.Token);
                var baseline = Sample(demo, 1, "你好");
                string status = "";
                Action<string> publish = text => status = text;
                Func<bool> valid = () => true;
                adapter.Incoming(baseline, valid, publish);
                adapter.ExecuteAsync(baseline, DesktopAction.Manage, null, valid).Wait();
                Expect(adapter.Managed == 1 && status == "", "基线不追发");
                clock.Advance(1);
                var greeting = Sample(demo, 2, "你好");
                adapter.Incoming(greeting, valid, publish);
                Expect(status.Contains("5 秒") && status.Contains("接管"), "显示托管倒计时");
                clock.Advance(5); adapter.Pulse();
                Expect(status.Contains("演练已回显") && status.Contains("未真实发送"), "离线回显");
                clock.Advance(1);
                adapter.Incoming(Sample(demo, 3, "谢谢"), valid, publish);
                var risky = Sample(demo, 4, "帮我留位，订金能退吧？");
                adapter.Incoming(risky, valid, publish);
                clock.Advance(10); adapter.Pulse();
                Expect(status == "有一项决策需要你确认" && adapter.Pending == 1 && adapter.Managed == 0, "重大来信作废旧倒计时");
                string refused = adapter.ExecuteAsync(risky, DesktopAction.Confirm, "我先核实", valid).Result;
                Expect(refused.Contains("单独批准") && adapter.Pending == 1, "普通确认不得代批");
                string result = adapter.ExecuteAsync(risky, DesktopAction.Approve, "我先核实", valid).Result;
                Expect(result.Contains("演练已回显") && adapter.Pending == 0 && adapter.Managed == 0, "逐条批准仅模拟");
                adapter.ExecuteAsync(risky, DesktopAction.Manage, null, valid).Wait();
                clock.Advance(1);
                var last = Sample(demo, 5, "你好");
                adapter.Incoming(last, valid, publish);
                adapter.ExecuteAsync(last, DesktopAction.TakeOver, null, valid).Wait();
                clock.Advance(5); adapter.Pulse();
                Expect(adapter.Managed == 0 && !status.Contains("回显"), "接管后倒计时不可执行");
                stop.Cancel(); adapter.Pulse();
                Expect(adapter.BlockReason(last, DesktopAction.Confirm) != null, "停用后禁止确认");
                adapter.Pause();
            }
        }
    }
}
#endif
