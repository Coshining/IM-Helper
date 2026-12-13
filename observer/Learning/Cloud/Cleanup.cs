using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace IMHelper.Learning
{
    public enum CleanupStep { EndJob, StopService, Deployment, Model, JobRecord, TrainingFile, ValidationFile }
    public enum CleanupStatus { Check, Pending, Confirmed, Manual, ManualPending, Verified, Failed }

    public sealed class CleanupItem
    {
        public CleanupStep Step;
        public string Resource, Result, Receipt, Updated;
        public CleanupStatus Status;
        public Guid Readback;

        internal bool Closed { get { return Status == CleanupStatus.Confirmed || Status == CleanupStatus.Verified; } }
        internal bool Operational { get { return Step == CleanupStep.StopService || Step == CleanupStep.EndJob; } }
        internal void Mark(CleanupStatus status, string result)
        {
            Updated = DateTimeOffset.Now.ToString("o");
            Status = status;
            Result = result;
        }
    }

    public sealed class CleanupBatch
    {
        public Ownership Owner;
        public string Version, RevokedAt, ArchivedAt;
        public List<CleanupItem> Items = new List<CleanupItem>();

        internal CleanupItem Find(CleanupStep step) { return Items.SingleOrDefault(item => item.Step == step); }

        internal void Sync(Record state)
        {
            Workflow.Require(state.Version == Version, "清理版本不一致，请重新读取。");
            bool jobUnknown = state.Pending == "授权创建训练";
            bool serviceUnknown = state.Pending == "授权部署";
            Add(CleanupStep.EndJob, state.TaskId, jobUnknown, state.CancelRequested);
            Add(CleanupStep.StopService, state.Deployment, serviceUnknown, state.StopRequested);
            Add(CleanupStep.Deployment, state.Deployment, serviceUnknown);
            Add(CleanupStep.Model, state.Model, jobUnknown || (state.TaskId != null && !JobEnded(state.Remote)));
            Add(CleanupStep.JobRecord, state.TaskId, jobUnknown);
            Add(CleanupStep.TrainingFile, state.Training, state.Pending == "授权上传训练");
            Add(CleanupStep.ValidationFile, state.Validation, state.Pending == "授权上传验证");
            if (state.Deployment != null && state.DeploymentState == "STOPPED")
            {
                Find(CleanupStep.StopService).Readback = state.ServiceReadback;
                Find(CleanupStep.StopService).Mark(CleanupStatus.Confirmed, "云端已停止，不代表部署已删除");
            }
            if (state.TaskId != null && JobEnded(state.Remote))
            {
                Find(CleanupStep.EndJob).Readback = state.TaskReadback;
                Find(CleanupStep.EndJob).Mark(CleanupStatus.Confirmed, "云端训练已结束：" + state.Remote);
                var output = Find(CleanupStep.Model);
                if (output != null && output.Resource == null && state.Model == null && state.Remote != "SUCCEEDED" && state.Remote != "SUCCEED")
                    output.Mark(CleanupStatus.Manual, "训练未成功，仍需核实是否存在中间产物");
            }
        }

        static bool JobEnded(string status)
        {
            return status == "SUCCEEDED" || status == "SUCCEED" || status == "FAILED" || status == "CANCELED" || status == "CANCELLED";
        }

        void Add(CleanupStep step, string resource, bool unknown, bool requested = false)
        {
            if (resource == null && !unknown) return;
            var item = Find(step);
            if (item != null && item.Resource == resource) return;
            Workflow.Require(item == null || item.Resource == null, "关联资源号变化，停止清理，请核对云端。");
            if (item == null) { item = new CleanupItem { Step = step }; Items.Add(item); }
            item.Resource = resource;
            item.Receipt = null;
            if (resource == null) item.Mark(CleanupStatus.Manual, "资源号未知，按版本时间核对控制台和工单");
            else if (!item.Operational) item.Mark(CleanupStatus.Manual, "需手工删除并核验");
            else if (requested) item.Mark(CleanupStatus.Pending, "此前有申请，请查询终态");
            else item.Mark(CleanupStatus.Check, "待查询并按需终止");
        }

        internal void CheckOrder(CleanupItem item)
        {
            Workflow.Require(item != null && Items.Contains(item) && !item.Closed, "请选择本批未完成项。");
            if (item.Operational) return;
            Workflow.Require(Items.Where(entry => entry.Operational).All(entry => entry.Closed), "先核实训练结束和 MU 停止。");
            if (item.Step == CleanupStep.Model)
                Workflow.Require(Find(CleanupStep.Deployment) == null || Find(CleanupStep.Deployment).Closed, "请先核实部署已删除。");
        }
    }

    internal sealed partial class Workflow
    {
        internal void Revoke()
        {
            DisableVersion();
            journal.Save("已撤销并清理本地样本");
        }

        internal void DisableVersion()
        {
            Require(State.Version != null, "没有当前版本。");
            State.Revoked = true;
            State.Active = Base;
            State.Prior = State.Card = State.Baseline = State.Source = null;
            State.Items.Clear(); State.Trials.Clear();
            State.Stage = "已停用并清理本地样本";
            State.EnsureCleanup();
        }

        internal CleanupItem Target(string version, CleanupStep step)
        {
            Require(State.Revoked && State.Cleanup != null && State.Version == version && State.Cleanup.Version == version,
                "先撤销对应版本并核实资源清单。");
            var item = State.Cleanup.Find(step);
            State.Cleanup.CheckOrder(item);
            return item;
        }

        internal void Manual(string version, CleanupStep step, string resource, string receipt, CleanupStatus result)
        {
            var item = Target(version, step);
            Require(resource == item.Resource && !String.IsNullOrWhiteSpace(receipt) &&
                Regex.IsMatch(receipt, @"\A[A-Za-z0-9_.-]{4,64}\z") && !receipt.StartsWith("sk-", StringComparison.OrdinalIgnoreCase),
                "请核对资源号，只填工单或凭证编号（4 至 64 位），不要填密钥或正文。");
            Require(result == CleanupStatus.ManualPending || result == CleanupStatus.Verified || result == CleanupStatus.Failed,
                "人工记录不能标为云端接口已确认。");
            Require(result != CleanupStatus.Verified || item.Status == CleanupStatus.ManualPending && item.Receipt == receipt,
                "请先逐项登记工单，再凭同一编号核实最终结果。");
            item.Receipt = receipt;
            item.Mark(result, result == CleanupStatus.Verified ? "本人已核验，非接口回读" :
                result == CleanupStatus.Failed ? "人工核查失败，请联系百炼支持" : "本人已提工单或已操作，待复核");
            journal.Save("人工清理登记 " + step + " " + result);
        }

        internal void Archive(string version)
        {
            Require(State.Revoked && State.Cleanup != null && State.Version == version && State.Cleanup.Version == version &&
                State.Cleanup.Items.All(item => item.Closed), "仍有未核实资源，不能归档或覆盖。");
            journal.Archive();
        }
    }
}
