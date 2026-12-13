using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace IMHelper.Learning
{
    internal static partial class Checks
    {
        static void CleanupChecks(string root)
        {
            string logs = Path.GetFullPath(Path.Combine(root, "../../../logs"));
            Func<string, Workflow> open = who => new Workflow(new Journal(root, logs, "demo", who));
            var flow = open("deploy");
            string version = flow.State.Version;
            var batch = flow.State.Cleanup;
            Check(batch.Version == version && batch.Items.Count == 7 && batch.Find(CleanupStep.StopService).Status == CleanupStatus.Confirmed &&
                batch.Find(CleanupStep.Deployment).Status == CleanupStatus.Manual && Denied(() => flow.Archive(version)),
                "T18 stopped is not deleted; all seven resource steps survive restart");
            Check(Denied(() => flow.Manual(version, CleanupStep.Model, "custom", "work1", CleanupStatus.ManualPending)) &&
                Denied(() => flow.Manual("wrong", CleanupStep.Deployment, "mu-demo", "work1", CleanupStatus.ManualPending)) &&
                Denied(() => flow.Manual(version, CleanupStep.Deployment, "other", "work1", CleanupStatus.ManualPending)) &&
                Denied(() => flow.Manual(version, CleanupStep.Deployment, "mu-demo", "work1", CleanupStatus.Verified)),
                "T18 guard order, version, resource ID and manual verification");
            var fake = new MockCloud();
            using (var cloud = new Bailian("mock", CancellationToken.None, fake))
            {
                Check(flow.State.Active == Workflow.Base && flow.State.Card == null && flow.State.Trials.Count == 0 &&
                    Denied(() => flow.Generate(cloud, "test", Workflow.Base, 1, 5, true)) && Denied(() => flow.Bind(Workflow.Fine, true)) &&
                    fake.Generated == 0, "T18 revoked version blocked before HTTP");
            }
            foreach (var item in batch.Items.Where(entry => !entry.Closed))
            {
                string ticket = "test-" + item.Step;
                flow.Manual(version, item.Step, item.Resource, ticket, CleanupStatus.ManualPending);
                flow = open("deploy");
                if (!Denied(() => flow.Manual(version, item.Step, item.Resource, ticket + "x", CleanupStatus.Verified))) throw new Exception();
                flow.Manual(version, item.Step, item.Resource, ticket, CleanupStatus.Verified);
            }
            flow.Archive(version);
            flow = open("deploy");
            Check(flow.State.Version == null && flow.State.Archives.Single().Items.Count(item => item.Status == CleanupStatus.Verified) == 5 &&
                flow.State.Reserved > 0, "T18 retained manual receipts, version and budget after archive");
            flow = open("unknown"); flow.Revoke();
            Check(flow.State.Cleanup.Find(CleanupStep.EndJob).Resource == null && flow.State.Cleanup.Find(CleanupStep.Model) != null &&
                Denied(() => flow.Archive(flow.State.Version)), "T18 ambiguous submission preserved, no false deletion");
            var legacy = new Journal(root, logs, "demo", "legacy");
            legacy.State.Version = "legacy"; legacy.State.Revoked = true; legacy.State.Pending = "授权上传训练";
            legacy.State.Archives = null; legacy.Save("合成旧版记录");
            flow = open("legacy");
            Check(flow.State.Cleanup.Items.Single().Step == CleanupStep.TrainingFile && flow.State.Archives.Count == 0,
                "T18 legacy revoked record migration retains uncertain upload");
        }
    }
}
