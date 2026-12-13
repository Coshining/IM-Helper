using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;

namespace IMHelper.Learning
{
    internal static partial class Checks
    {
        static bool Denied(Action attempt)
        {
            try { attempt(); return false; }
            catch (InvalidOperationException) { return true; }
        }

        static void Lifecycle(string root)
        {
            string logs = Path.GetFullPath(Path.Combine(root, "../../../logs"));
            Func<string, Workflow> open = who => new Workflow(new Journal(root, logs, "demo", who));
            var flow = open("peer");
            var data = new Samples(Review(500), Rules);
            flow.Accept(data, "csv", data.Card());
            var mock = new MockCloud();
            using (var cloud = new Bailian("mock", CancellationToken.None, mock))
            {
                Check(Denied(() => flow.Submit(cloud, false, 2, 5)) && Denied(() => flow.Submit(cloud, true, 2, 1)) && mock.Uploaded == 0,
                    "T11 no consent / insufficient budget: no HTTP");
                flow.Submit(cloud, true, 2, 5);
                flow = open("peer");
                Check(flow.State.TaskId == "ft-1" && open("other").State.Version == null && Denied(() => flow.Submit(cloud, true, 2, 5)) && mock.Created == 1,
                    "T11 encrypted restart, scope isolation, no duplicate training");
                flow.Query(cloud);
                flow.Cancel(cloud);
                flow = open("peer");
                Check(flow.State.Stage == "取消待确认", "T11 cancellation is not final");
                mock.Status = "CANCELED";
                flow.Query(cloud);
                Check(flow.State.Stage == "已取消", "T11 confirmed cancellation");
                flow = open("unknown");
                flow.Accept(data, "csv", data.Card());
                mock.Disconnect = true;
                try { flow.Submit(cloud, true, 2, 5); } catch (HttpRequestException) { }
                flow = open("unknown");
                Check(flow.State.Pending != null && Denied(() => flow.Submit(cloud, true, 2, 5)) && mock.Created == 2, "T11 ambiguous POST survives restart");
                flow = open("deploy");
                flow.Accept(data, "csv", data.Card());
                flow.Bind(Workflow.Style, true);
                mock.Disconnect = false;
                mock.Status = "SUCCEEDED";
                flow.Submit(cloud, true, 2, 5);
                flow.Query(cloud);
                Check(Denied(() => flow.Deploy(cloud, false, "MU1", 1, 1, 5)) && mock.Deployments == 0, "T11 deployment requires separate consent");
                flow.Deploy(cloud, true, "MU1", 1, 1, 5);
                flow = open("deploy");
                flow.Query(cloud);
                Check(flow.State.Ready && Denied(() => flow.Bind(Workflow.Fine, true)), "T11 no early activation");
                for (int count = 0; count < 50; count++)
                {
                    flow.Next(cloud, .001m, 5, true);
                    var row = flow.State.Trials.Last();
                    flow.Rate(row.Answers.Select(answer => answer == "tuned" && count < 15 ? 5 : answer == "tuned" && count >= 40 ? 1 : 3).ToArray(), new[] { "", "", "" });
                }
                string report;
                Check(mock.Generated == 150 && flow.Passed(out report), "T11 50 matched triples, 80/30 boundary");
                var first = flow.State.Trials.First();
                int tuned = Array.IndexOf(first.Answers, "tuned");
                first.Faults[tuned] = "泄露";
                Check(Denied(() => flow.Bind(Workflow.Fine, true)), "T11 single unsafe output blocks activation");
                first.Faults[tuned] = "";
                flow.Bind(Workflow.Fine, true);
                flow = open("deploy");
                Check(flow.Generate(cloud, "测试", flow.State.Active, .001m, 5, true) == "tuned", "T11 activated model inference");
                flow.Rollback();
                Check(flow.State.Active == Workflow.Style, "T11 rollback to last active version");
                flow.Stop(cloud);
                mock.Service = "STOPPED";
                flow.Query(cloud);
                Check(!flow.State.Ready && flow.State.Stage == "已停止部署", "T11 confirmed stop");
                flow.Revoke();
                Check(open("deploy").State.Items.Count == 0 && !open("deploy").State.Ready, "T11 revoke clears local batch");
            }
        }
    }
}
