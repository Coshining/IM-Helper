using System;
using System.IO;
using System.Linq;
using System.Net.Http;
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
            RemoteCleanup(open);
            using (var page = new TrainingPage("demo", "stop-revoked", false, CancellationToken.None,
                () => new Journal(root, logs, "demo", "stop-revoked"), delegate { }))
                Check(page.CheckCleanup(), "T18 offline page shows stop and outstanding deletion separately; archive locked");
        }

        static void RemoteCleanup(Func<string, Workflow> open)
        {
            var mock = new MockCloud();
            using (var api = new Bailian("mock", CancellationToken.None, mock))
            {
                var samples = new Samples(Review(500), Rules);
                var flow = open("cancel-revoked");
                flow.Accept(samples, "csv", samples.Card());
                flow.Submit(api, true, 2, 5);
                flow.Revoke();
                string version = flow.State.Version;
                flow.Query(api);
                flow.Cancel(api);
                flow = open("cancel-revoked");
                Check(flow.State.Cleanup.Find(CleanupStep.EndJob).Status == CleanupStatus.Pending && Denied(() => flow.Cancel(api)) &&
                    mock.Cancels == 1, "T18 canceled request persisted; never repeat after restart");
                mock.Status = "SUCCEEDED";
                flow.Query(api);
                Check(flow.State.Cleanup.Find(CleanupStep.EndJob).Closed && flow.State.Cleanup.Find(CleanupStep.Model).Resource == "custom" &&
                    !flow.State.Cleanup.Find(CleanupStep.JobRecord).Closed && Denied(() => flow.Deploy(api, true, "MU1", 1, 1, 5)),
                    "T18 training completed during cancellation; track late model, block deployment");

                foreach (string scope in new[] { "stop-revoked", "stop-disconnected" })
                {
                    flow = open(scope);
                    flow.Accept(samples, "csv", samples.Card());
                    flow.Submit(api, true, 2, 5);
                    flow.Query(api);
                    flow.Deploy(api, true, "MU1", 1, 1, 5);
                    mock.Service = "RUNNING";
                    flow.Query(api);
                    Check(Denied(() => flow.RequestCleanup(api, version, CleanupStep.StopService)), "T18 cleanup requires local revocation");
                    flow.Revoke();
                    mock.DropStop = scope == "stop-disconnected";
                    int previous = mock.Stops;
                    try { flow.Stop(api); } catch (HttpRequestException) { if (!mock.DropStop) throw; }
                    flow = open(scope);
                    var expected = mock.DropStop ? CleanupStatus.Failed : CleanupStatus.Pending;
                    Check(flow.State.Cleanup.Find(CleanupStep.StopService).Status == expected && Denied(() => flow.Stop(api)) &&
                        mock.Stops == previous + 1, "T18 MU " + expected + " persisted without retry");
                    mock.Service = "STOPPED";
                    mock.QueryDenied = true;
                    Check(Denied(() => flow.Query(api)) && !flow.State.Cleanup.Find(CleanupStep.StopService).Closed, "T18 access denied cannot confirm stop");
                    mock.QueryDenied = false;
                    mock.DeploymentOwner = "wrong";
                    Check(Denied(() => flow.Query(api)) && !flow.State.Cleanup.Find(CleanupStep.StopService).Closed, "T18 wrong model cannot confirm stop");
                    mock.DeploymentOwner = "custom";
                    flow.Query(api);
                    Check(flow.State.Cleanup.Find(CleanupStep.StopService).Closed && !flow.State.Cleanup.Find(CleanupStep.Deployment).Closed &&
                        !flow.State.Ready, "T18 stop readback distinct from deployment deletion");
                }
            }
        }
    }

    internal sealed partial class TrainingPage
    {
        internal bool CheckCleanup()
        {
            LoadStore(); Display();
            bool shown = steps.Items.Count == 7 && !archive.Enabled && SelectedItem().Step == CleanupStep.Deployment &&
                steps.Items.Cast<string>().Any(text => text.Contains("停止 MU · 云端已确认")) &&
                detail.Text.Contains("删除部署") && !refreshRemote.Enabled && !verifyManual.Enabled && submitManual.Enabled;
            Display();
            return shown && SelectedItem().Resource == "mu-demo";
        }
    }
}
