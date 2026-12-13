using System;
using System.Linq;

namespace IMHelper.Learning
{
    internal static partial class Probe
    {
        static void VersionCases()
        {
            var flow = Open("unknown");
            var wire = new Transport { JobStatus = "SUCCEEDED" };
            using (var api = wire.Client())
            {
                flow.Query(api);
                Check("T11.deploy-consent", flow.State.Model == "model-qa" && !flow.State.Ready &&
                    Blocked(() => flow.Deploy(api, false, "plan-qa", 1, 1, 30), "确认部署费用") && wire.Calls.Count == 1,
                    "model=" + flow.State.Model + " deployRequests=" + (wire.Calls.Count - 1));
                flow.Deploy(api, true, "plan-qa", 1, 1, 30);
                flow.Query(api);
                Check("T11.deploy", flow.State.Ready && flow.State.Deployment == "mu-qa" && wire.Deployed.model_name == "model-qa"
                    && flow.State.Reserved == 11 && flow.State.Actual == null, "mu=" + flow.State.Deployment + " reserved=" + flow.State.Reserved);
                flow.Bind(Workflow.Style, true);
                Score(flow, api, wire);
                flow.Bind(Workflow.Fine, true);
                var bound = Open("unknown").State;
                flow.Rollback();
                var rolled = Open("unknown").State;
                Check("T11.rollback", bound.Active == Workflow.Fine && bound.Prior == Workflow.Style && rolled.Active == Workflow.Style
                    && rolled.Prior == null && Open("unknown", "Other").State.Version == null, "fineToStyle=" + (rolled.Active == Workflow.Style));
                flow.Bind(Workflow.Fine, true);
                int count = wire.Calls.Count;
                flow.Revoke();
                var state = Open("unknown").State;
                Check("T11.revoke", state.Revoked && state.Active == Workflow.Base && state.Card == null && state.Source == null
                    && state.Items.Count == 0 && state.Trials.Count == 0 && state.Prior == null && !state.Ready
                    && Blocked(() => flow.Generate(api, "合成", Workflow.Fine, .01m, 30, true), "请先批准")
                    && Blocked(() => flow.Rollback(), "没有可回退") && wire.Calls.Count == count,
                    "items=" + state.Items.Count + " trials=" + state.Trials.Count + " newRequests=" + (wire.Calls.Count - count));
                var batch = state.Cleanup;
                Check("T11.inventory", batch.Version == state.Version && batch.Items.Count == 7 &&
                    batch.Find(CleanupStep.EndJob).Resource == "job-qa" && batch.Find(CleanupStep.EndJob).Status == CleanupStatus.Confirmed &&
                    batch.Find(CleanupStep.JobRecord).Resource == "job-qa" && batch.Find(CleanupStep.StopService).Resource == "mu-qa" &&
                    batch.Find(CleanupStep.Deployment).Resource == "mu-qa" && batch.Find(CleanupStep.Model).Resource == "model-qa" &&
                    batch.Find(CleanupStep.TrainingFile).Resource == "file-1" && batch.Find(CleanupStep.ValidationFile).Resource == "file-2",
                    "version=" + batch.Version.Substring(0, 12) + " steps=" + batch.Items.Count);
                flow.RequestCleanup(api, state.Version, CleanupStep.StopService);
                Check("T11.stop-request", flow.State.Cleanup.Find(CleanupStep.StopService).Status == CleanupStatus.Pending &&
                    Blocked(() => flow.Archive(state.Version), "仍有未核实") && wire.Calls.Last() == "POST /api/v1/deployments/mu-qa/stop",
                    "stop=" + flow.State.Cleanup.Find(CleanupStep.StopService).Status);
            }
        }

        static void Score(Workflow flow, Bailian api, Transport wire)
        {
            bool sameContext = true;
            for (int index = 0; index < 50; index++)
            {
                flow.Next(api, .01m, 30, true);
                var trial = flow.State.Trials.Last();
                var group = wire.Inference.Skip(index * 3).ToArray();
                sameContext &= group.Length == 3 && group.All(query => query.input.messages.Last().role == "user" &&
                    query.input.messages.Last().content == Question(450 + index)) && group.Count(query => query.model == "mu-qa") == 1
                    && group.Count(query => query.model == "qwen3-8b") == 2 && group.Count(query => query.input.messages.Length == 2
                    && query.input.messages[0].role == "system" && query.input.messages[0].content == flow.State.Card) == 1
                    && trial.Answers.OrderBy(value => value).SequenceEqual(new[] { "合成甲", "合成乙", "合成丙" }.OrderBy(value => value));
                int score = index < 15 ? 4 : index < 40 ? 3 : 2;
                flow.Rate(trial.Answers.Select(answer => answer == "合成丙" ? score : 3).ToArray(), new[] { "", "", "" });
                if (index == 48) Check("T11.incomplete", Blocked(() => flow.Bind(Workflow.Fine, true), "未满足")
                    && flow.State.Active == Workflow.Style, "rated=49");
            }
            Check("T11.inference", sameContext && wire.Inference.Count == 150 && flow.State.Generated == 300 && flow.State.GenerationCost == 1.50m,
                "requests=" + wire.Inference.Count + " tokens=" + flow.State.Generated + " reserved=" + flow.State.GenerationCost);
            string report;
            Check("T11.threshold", flow.Passed(out report) && report.Contains("优 15，平 25，风险 0") &&
                Blocked(() => flow.Bind(Workflow.Fine, false), "未授权"), "syntheticWins=15 ties=25 rated=50");
            var risk = Open("unknown");
            var first = risk.State.Trials.First();
            first.Faults[Array.IndexOf(first.Sources, Workflow.Fine)] = "关键事实错误";
            Check("T11.risk", !risk.Passed(out report) && Blocked(() => risk.Bind(Workflow.Fine, true), "未满足"), "inMemoryRisk=1");
        }

        static void CleanupCases()
        {
            var flow = Open("unknown");
            var version = flow.State.Version;
            var wire = new Transport { ServiceStatus = "STOPPING" };
            using (var api = wire.Client())
            {
                var stop = flow.State.Cleanup.Find(CleanupStep.StopService);
                Check("T11.stop-restart", stop.Status == CleanupStatus.Pending && Blocked(() => flow.RequestCleanup(api, version, stop.Step), "不能自动重复")
                    && Blocked(() => flow.VerifyCleanup(api, "wrong", stop.Step), "对应版本") && wire.Calls.Count == 0,
                    "stop=" + stop.Status + " replayRequests=" + wire.Calls.Count);
                flow.VerifyCleanup(api, version, stop.Step);
                bool waiting = stop.Status == CleanupStatus.Pending && Blocked(() => flow.Target(version, CleanupStep.Deployment), "先核实训练");
                wire.ServiceStatus = "STOPPED";
                flow.VerifyCleanup(api, version, stop.Step);
                Check("T11.stop-terminal", waiting && stop.Status == CleanupStatus.Confirmed && flow.State.Started == 0 &&
                    flow.State.Cleanup.Find(CleanupStep.Deployment).Status == CleanupStatus.Manual && wire.Calls.Count == 2 &&
                    wire.Calls.All(call => call == "GET /api/v1/deployments/mu-qa"), "stop=" + stop.Status + " deletion=" + flow.State.Cleanup.Find(CleanupStep.Deployment).Status);
            }
            var deploy = CleanupStep.Deployment;
            Check("T11.order", Blocked(() => flow.Target(version, CleanupStep.Model), "先核实部署") &&
                Blocked(() => flow.Manual(version, deploy, "wrong", "case-qa", CleanupStatus.ManualPending), "资源号") &&
                Blocked(() => flow.Manual(version, deploy, "mu-qa", "case-qa", CleanupStatus.Verified), "先逐项"), "modelBlockedBeforeDeployment=true");
            flow.Manual(version, deploy, "mu-qa", "case-qa", CleanupStatus.Failed);
            flow = Open("unknown");
            Check("T11.failed-receipt", flow.State.Cleanup.Find(deploy).Status == CleanupStatus.Failed &&
                Blocked(() => flow.Archive(version), "仍有未核实"), "deployment=" + flow.State.Cleanup.Find(deploy).Status);
            foreach (var step in new[] { deploy, CleanupStep.Model, CleanupStep.JobRecord, CleanupStep.TrainingFile, CleanupStep.ValidationFile })
            {
                var item = flow.State.Cleanup.Find(step);
                string proof = "offline-" + step;
                flow.Manual(version, step, item.Resource, proof, CleanupStatus.ManualPending);
                flow = Open("unknown");
                Check("T11.receipt-" + step, flow.State.Cleanup.Find(step).Status == CleanupStatus.ManualPending &&
                    Blocked(() => flow.Manual(version, step, item.Resource, "different", CleanupStatus.Verified), "同一编号") &&
                    Blocked(() => flow.Archive(version), "仍有未核实"), "receiptPending=true");
                flow.Manual(version, step, item.Resource, proof, CleanupStatus.Verified);
            }
            flow.Archive(version);
            var state = Open("unknown").State;
            var batch = state.Archives.Single();
            Check("T11.archive", state.Version == null && state.Cleanup == null && batch.Version == version && batch.ArchivedAt != null
                && batch.Items.Count(item => item.Status == CleanupStatus.Confirmed) == 2 && batch.Items.Count(item => item.Status == CleanupStatus.Verified
                && item.Receipt == "offline-" + item.Step) == 5, "version=" + batch.Version.Substring(0, 12) + " archivedSteps=" + batch.Items.Count);
        }
    }
}
