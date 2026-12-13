#if DECISION_PRIVACY_CHECKS
using System;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.Privacy;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private static CleanupExecutionContext Ticket(CleanupInventory items)
        {
            return new CleanupExecutionContext(items, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);
        }

        private static void PrivacyCases(string directory)
        {
            var root = Path.Combine(directory, "privacy");
            var modules = new DesktopModules();
            var registry = new PrivacyRegistry();
            modules.BindPrivacy(registry);
            Expect(registry.Find(PrivacyModule.Decisions) != null, "注册决策清理器");
            var clock = new Clock();
            var router = new DecisionRouter(modules, root, clock);
            var inventory = new DecisionInventory(router);
            var cleaner = new DecisionCleaner(router);
            var target = PrivacyTarget.ForDrill(DecisionRouter.DrillPlugin, "demo-account", "one");
            Expect(inventory.Read(target).Artifacts.Count == 0 && !Directory.Exists(root), "无数据盘点不得建库");
            var scope = new DesktopScope(target.Account, target.Contact, false, true, CancellationToken.None);
            var other = new DesktopScope(target.Account, "other", false, true, CancellationToken.None);
            var old = Sample(scope, 1, "你好");
            router.Incoming(old, () => true, null);
            router.ExecuteAsync(old, DesktopAction.Manage, null, () => true).Wait();
            clock.Advance(1);
            var next = Sample(scope, 2, "你好");
            router.Incoming(next, () => true, null);
            router.Incoming(Sample(other, 2, "订金"), () => true, null);
            Expect(router.Managed == 1 && router.Pending == 1, "待发与其他会话隔离");
            Expect(router.RevokeDecisions(PrivacyTarget.ForAccount("demo", target.Account)) && router.Managed == 1,
                "正式账号范围不能影响演练");
            Expect(router.RevokeDecisions(target) && router.Managed == 0 && router.Pending == 1, "精确排空倒计时");
            clock.Advance(10); router.For(scope).Pulse();
            Expect(router.BlockReason(next, DesktopAction.Confirm) != null, "撤销后旧点击失效");
            router.Pause();
            using (var demo = new DecisionEngine(Path.Combine(root, "demo"), target.Account, clock))
                Expect(demo.History(scope.Contact).Length == 0 && demo.Inbox().Length == 1, "未提交且旁路待办完整");

            var exact = PrivacyTarget.ForSession("virtual", "review", "test");
            var accountRoot = Path.Combine(root, "accounts");
            var first = Key("test", 1);
            var second = Key("test", 2);
            var input = clock.Live("付款"); input.SourcePlugin = "virtual"; input.SourcePosition = 1;
            using (var engine = new DecisionEngine(accountRoot, first.Account, clock))
            {
                engine.Observe(first, input);
                var view = engine.Present(first, Reply());
                engine.Confirm(view, Authority.PersonalApproval);
                var sent = Begin(engine, view, engine.Read(first.Chat).Intent);
                Expect(engine.ObserveEcho(Bubble(view, sent.Id)), "保留回显前置");
                input.SourcePosition = 2; engine.Observe(second, input);
                view = engine.Present(second, Reply());
                engine.Confirm(view, Authority.PersonalApproval);
                Expect(Begin(engine, view, engine.Read(first.Chat).Intent) != null, "保留未结前置");
            }
            var before = inventory.Read(exact);
            Expect(before.Artifacts.Count == 3 && before.Artifacts.All(item => exact.SameAs(item.Owner)) &&
                inventory.Read(exact).Revision == before.Revision, "草稿正文证据独立盘点");
            Expect(inventory.Read(PrivacyTarget.ForGroup("virtual", "review", "test")) == null &&
                inventory.Read(PrivacyTarget.ForSession("other", "review", "test")) == null, "禁止错群错插件");
            bool rejected = false;
            try { cleaner.Clean(Ticket(new CleanupInventory(exact, PrivacyModule.Decisions, Guid.NewGuid(),
                before.Artifacts, before.Cloud))); } catch (InvalidOperationException) { rejected = true; }
            Expect(rejected && inventory.Read(exact).Artifacts.Count == 3, "旧版本不可清理");
            var ticket = Ticket(before);
            cleaner.Clean(ticket); cleaner.Clean(ticket);
            Expect(inventory.Read(exact).Artifacts.Count == 0, "幂等清理后独立核销");
            using (var vault = new Vault(accountRoot, exact.Account, clock.UtcNow, true))
            {
                var record = vault.Data.Chats[exact.Contact];
                Expect(record.SourcePosition == 2 && record.History.Count == 2 && record.History[0].Status == Stage.Echoed &&
                    record.Unsettled.Status == Stage.Submitting, "清理不改去重、回显与未结操作");
            }
        }
    }
}
#endif
