using System;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.Privacy;

namespace IMHelper.Learning
{
    internal static partial class Checks
    {
        static CleanupExecutionContext Execution(CleanupInventory inventory)
        {
            return new CleanupExecutionContext(inventory, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);
        }

        static void PrivacyChecks(string build)
        {
            var registry = new PrivacyRegistry();
            var modules = new DesktopModules();
            modules.BindPrivacy(registry);
            var pair = registry.Find(PrivacyModule.Learning);
            var target = PrivacyTarget.ForSession("plugin", "demo", "peer");
            var drill = PrivacyTarget.ForDrill("plugin", "demo", "peer");
            CheckDrain(modules, target);
            Check(pair != null && pair.Cleaner.Supports(target) && pair.Cleaner.Supports(drill) &&
                !pair.Cleaner.Supports(PrivacyTarget.ForGroup("plugin", "demo", "peer")) &&
                !pair.Cleaner.Supports(PrivacyTarget.ForAccount("plugin", "demo")) &&
                !pair.Cleaner.Supports(PrivacyTarget.ForDrill("plugin", "demo", "peer", true)), "T18 registry: exact private and drill private only");

            var root = Path.Combine(build, "privacy");
            var logs = Path.GetFullPath(Path.Combine(build, "../../../logs"));
            var source = new LearningSource(() => root, () => logs);
            var inventory = new LearningInventory(source);
            var cleaner = new LearningCleaner(source);
            var empty = inventory.Read(target);
            Check(empty.Artifacts.Count == 0 && empty.Revision != Guid.Empty && inventory.Read(target).Revision == empty.Revision &&
                !Directory.Exists(root), "T18 independent empty snapshot without creating directories");
            var other = PrivacyTarget.ForSession("another", "demo", "peer");
            var samples = new Samples(Review(500), Rules);
            foreach (var scope in new[] { target, other, drill })
                new Workflow(source.Open(scope)).Accept(samples, "synthetic", samples.Card());
            var previous = inventory.Read(target);
            var store = source.Open(target);
            var flow = new Workflow(store);
            flow.Bind(Workflow.Style, true);
            Check(Denied(() => cleaner.Clean(Execution(previous))) && source.Open(target).State.Card != null,
                "T18 stale revision cannot clear current version");
            var mock = new MockCloud { Status = "SUCCEEDED" };
            using (var api = new Bailian("mock", CancellationToken.None, mock))
            {
                flow.Submit(api, true, 2, 5);
                flow.Query(api);
                flow.Deploy(api, true, "MU1", 1, 1, 5);
                flow.Query(api);
                flow.Next(api, .001m, 5, true);
                var snapshot = inventory.Read(target);
                Check(snapshot.Artifacts.Count == 3 && snapshot.Artifacts.All(item => item.Owner.SameAs(target)) &&
                    snapshot.Cloud.Count == 7 && snapshot.Cloud.All(item => item.Version == store.State.Owner.Batch) &&
                    snapshot.Cloud.Count(item => item.State == CloudCleanupState.Confirmed && item.Receipt != Guid.Empty) == 1,
                    "T18 sample, style, evaluation with independent cloud proof");
                var partial = new CleanupInventory(target, PrivacyModule.Learning, snapshot.Revision, snapshot.Artifacts.Take(2), snapshot.Cloud);
                Check(Denied(() => cleaner.Clean(Execution(partial))), "T18 incomplete authorization cannot clear entire batch");
                var cost = store.State.Reserved;
                cleaner.Clean(Execution(snapshot));
                var after = new LearningInventory(source).Read(target);
                store.Refresh();
                Check(after.Artifacts.Count == 0 && store.State.Revoked && store.State.Items.Count == 0 && store.State.Card == null &&
                    store.State.Trials.Count == 0 && store.State.Active == Workflow.Base && store.State.Source == null &&
                    store.State.TaskId == "ft-1" && store.State.Deployment == "mu-demo" && store.State.Reserved == cost &&
                    after.Cloud.Select(item => item.Resource).SequenceEqual(snapshot.Cloud.Select(item => item.Resource)) &&
                    mock.Stops == 0 && mock.Cancels == 0, "T18 readback: only local derivatives cleared, cloud IDs and budget retained");
                cleaner.Clean(Execution(after));
                Check(inventory.Read(target).Revision == after.Revision && inventory.Read(drill).Artifacts.Count == 2 &&
                    inventory.Read(other).Artifacts.Count == 2, "T18 idempotent retry, cross-plugin and drill isolation");
                flow.Stop(api);
                Check(inventory.Read(target).Cloud.Count(item => item.State == CloudCleanupState.Requested) == 1,
                    "T18 stop request independently reloaded");
                mock.Service = "STOPPED";
                flow.Query(api);
                var stopped = inventory.Read(target);
                Check(stopped.Cloud.Count(item => item.Kind == CloudKind.Deployment && item.State == CloudCleanupState.Confirmed &&
                    item.Receipt != Guid.Empty) == 1 && stopped.Cloud.Any(item => item.Kind == CloudKind.Deployment &&
                    item.State == CloudCleanupState.ManualRequired), "T18 verified stop is not verified deletion");
            }
            var otherStore = source.Open(other);
            var beforeMix = inventory.Read(other);
            otherStore.State.Owner.Contributors = new[] { "peer", "other" };
            otherStore.Save("合成混批");
            Check(inventory.Read(other) == null && Denied(() => cleaner.Clean(Execution(beforeMix))) && source.Open(other).State.Items.Count == 500,
                "T18 mixed batch blocked both at inventory and cleanup");
            var uncertain = source.Open(drill);
            uncertain.State.Pending = "授权创建训练";
            uncertain.State.Training = "synthetic-file";
            uncertain.Save("合成未知请求");
            cleaner.Clean(Execution(inventory.Read(drill)));
            Check(source.Open(drill).State.Pending == "授权创建训练" && inventory.Read(drill).Cloud.Any(item => item.Kind == CloudKind.UnknownRequest),
                "T18 uncertain job preserved across drill cleanup");
            var legacy = new Journal(root, logs, "demo", "peer");
            new Workflow(legacy).Accept(samples, "synthetic", samples.Card());
            Check(inventory.Read(target) == null && inventory.Read(drill) != null, "T18 unscoped legacy ledger blocks real deletion only");
        }

        static void CheckDrain(DesktopModules modules, PrivacyTarget target)
        {
            foreach (PrivacyModule module in Enum.GetValues(typeof(PrivacyModule)))
                if (module != PrivacyModule.Learning) modules.RegisterPrivacyDrain(module, ignored => true);
            var access = modules.LearningSessions;
            var exact = new LearningScope(target.PluginId, target.Account, target.Contact, false);
            var unrelated = new LearningScope("another", target.Account, target.Contact, false);
            var drill = new LearningScope(target.PluginId, target.Account, target.Contact, true);
            using (var active = access.Open(exact, CancellationToken.None, CancellationToken.None))
            using (var other = access.Open(unrelated, CancellationToken.None, CancellationToken.None))
            using (var demo = access.Open(drill, CancellationToken.None, CancellationToken.None))
            {
                active.Run(() => Check(!modules.DrainPrivacy(target) && active.Stop.IsCancellationRequested &&
                    !other.Stop.IsCancellationRequested && !demo.Stop.IsCancellationRequested,
                    "T18 revoke cancels exact access, no completion with in-flight work"));
                Check(modules.DrainPrivacy(target), "T18 successful drain only after work exits");
                bool denied = false;
                try { access.Open(exact, CancellationToken.None, CancellationToken.None); }
                catch (OperationCanceledException) { denied = true; }
                Check(denied && modules.DrainPrivacy(PrivacyTarget.ForPlugin("another")) && other.Stop.IsCancellationRequested &&
                    !demo.Stop.IsCancellationRequested, "T18 no rebinding after revocation; plugin cannot revoke drill");
            }
        }
    }
}
