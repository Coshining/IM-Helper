#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.Privacy;
using IMHelper.Replies;

namespace IMHelper.Context
{
    public static partial class Checks
    {
        static void PrivacyCases(string root, string project)
        {
            var modules = new DesktopModules();
            var registry = new PrivacyRegistry();
            modules.BindPrivacy(registry);
            Require(registry.Find(PrivacyModule.Context) != null, "context-registration");
            var bridge = new ContextBridge(Path.Combine(root, "isolated"));
            var source = new ContextSource(bridge);
            var inventory = new ContextInventory(source);
            var cleaner = new ContextCleaner(source);
            var target = PrivacyTarget.ForSession("mock", "synthetic", "private");
            var other = PrivacyTarget.ForGroup("mock", "synthetic", "private");
            Require(!cleaner.Supports(PrivacyTarget.ForPlugin("mock")) &&
                !cleaner.Supports(PrivacyTarget.ForAccount("mock", "synthetic")), "no-broad-cleanup");
            Require(inventory.Read(target).Artifacts.Count == 0 && inventory.Read(target).Revision != Guid.Empty, "empty-inventory");
            using (var lifetime = new CancellationTokenSource())
            using (var access = new CancellationTokenSource())
            {
                var scope = new DesktopScope(target.Account, target.Contact, false, false, lifetime.Token);
                scope.Protect(plugin => access.Token);
                var turn = new DesktopTurn(scope, IntPtr.Zero, 1, null, lifetime.Token, false) {
                    Identity = new VerifiedIdentity(target.PluginId, scope.Account, scope.Contact, false, "", 1, 1, 1, lifetime.Token, () => true) };
                Require(scope.BindPlugin(turn.Identity), "plugin-proof");
                var knowledge = bridge.EditKnowledge(scope, ignored => { });
                var strategies = bridge.EditStrategies(scope, ignored => { });
                var general = Packages.Import(Path.Combine(project, "skills", "general-reply"));
                strategies.Install(general); strategies.Select(general.Digest, true);
                knowledge.Publish(knowledge.Draft("资料", "政策", "测试", Documents.Answer("营业", "九点"), DateTime.UtcNow.AddHours(1), true, true));
                knowledge.Bind("资料");
                Require(bridge.ResolveFaq(turn, "营业") != null, "faq-before-cleanup");
                var first = inventory.Read(target);
                strategies.Select(general.Digest);
                var context = new ReplyContext { Messages = new[] { new ReplyMessage(true, "营业") } };
                bridge.Supply(turn, context);
                Require(context.Evidence != null && context.Skill != null && bridge.Current(turn), "live-reference");
                Require(source.Drain(other) && context.Skill != null, "unrelated-drain");
                var exact = inventory.Read(target);
                Require(exact.Artifacts.Count == 2 && exact.Artifacts.All(item => item.Owner.SameAs(target) && item.Kind == ArtifactKind.Binding), "owners");
                Require(inventory.Read(other).Artifacts.Count == 0 && inventory.Read(PrivacyTarget.ForSession("second", target.Account, target.Contact)).Artifacts.Count == 0,
                    "isolated-inventory");
                DenyCleanup(cleaner, first);
                DenyCleanup(cleaner, new CleanupInventory(target, PrivacyModule.Context, exact.Revision,
                    exact.Artifacts.Select(item => new OwnedArtifact(other, item.Kind, item.Id)), exact.Cloud));
                DenyCleanup(cleaner, new CleanupInventory(target, PrivacyModule.Context, exact.Revision, exact.Artifacts.Take(1), exact.Cloud));
                using (var page = (LibraryPage)bridge.Open(scope, ignored => new LibraryPage(scope, knowledge)))
                {
                    page.Lifetime.Begin();
                    access.Cancel();
                    Require(bridge.ResolveFaq(turn, "营业") == null, "faq-during-drain");
                    Require(!source.Drain(target) && page.Lifetime.Stop.IsCancellationRequested, "busy-drain");
                    page.Lifetime.End();
                    Require(source.Drain(target) && context.Evidence == null && context.Skill == null && !bridge.Current(turn), "drained");
                }
                cleaner.Clean(Ticket(exact));
                var restarted = new ContextBridge(Path.Combine(root, "isolated"));
                var reopened = new ContextInventory(new ContextSource(restarted));
                var fresh = ManagedTurn(lifetime.Token, false, target.PluginId, target.Account, target.Contact);
                Require(fresh.Verified && restarted.ResolveFaq(fresh, "营业") == null, "faq-after-cleanup");
                Require(reopened.Read(target).Artifacts.Count == 0 && reopened.Read(target).Revision != exact.Revision, "restart-check");
                Reject(() => knowledge.Bind("资料"));
                Reject(() => strategies.Select(""));
                var preserved = new Strategies(Path.Combine(root, "isolated"), target.Account, "chat:unrelated");
                Require(preserved.Resolve().Digest == general.Digest && preserved.List().Length == 1 && knowledge.List().Length == 1, "retained-shared");
                var legacy = new Strategies(Path.Combine(root, "isolated"), target.Account, "chat:legacy");
                legacy.Select(general.Digest);
                Require(inventory.Read(PrivacyTarget.ForSession("mock", target.Account, "legacy")) == null &&
                    legacy.Resolve().Digest == general.Digest, "legacy-no-proof");
            }
        }

        static CleanupExecutionContext Ticket(CleanupInventory snapshot)
        {
            return new CleanupExecutionContext(snapshot, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);
        }

        static void DenyCleanup(ContextCleaner cleaner, CleanupInventory inventory)
        {
            try { cleaner.Clean(Ticket(inventory)); }
            catch (InvalidOperationException) { return; }
            throw new Exception("unexpected-cleanup");
        }
    }
}
#endif
