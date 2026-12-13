using System;

namespace IMHelper.Learning
{
    internal sealed partial class Workflow
    {
        internal void RequestCleanup(Bailian api, string version, CleanupStep step)
        {
            var item = Target(version, step);
            bool service = step == CleanupStep.StopService;
            Require(item.Operational && item.Resource != null && item.Status == CleanupStatus.Check,
                "请核实资源状态，不能自动重复请求。删除记录须由本人在控制台操作。");
            if (service)
            {
                Require(!State.StopRequested && State.Deployment == item.Resource &&
                    (State.DeploymentState == "RUNNING" || State.DeploymentState == "SCALING"), "请先查询 MU，核实是否可停止。");
                State.StopRequested = true;
            }
            else
            {
                Require(!State.CancelRequested && State.Model == null && State.TaskId == item.Resource && State.Remote == "RUNNING",
                    "请先查询，只有运行中的任务可申请取消。");
                State.CancelRequested = true;
            }
            State.Stage = service ? "停止待确认" : "取消待确认";
            item.Mark(CleanupStatus.Pending, "已登记请求，结果未知，请查询");
            journal.Save("清理申请 " + step);
            try
            {
                if (service)
                {
                    var response = api.Stop(item.Resource);
                    Require(response != null && (response.deployed_model == null || response.deployed_model == item.Resource) &&
                        (response.status == "STOPPING" || response.status == "STOPPED"), "未收到对应 MU 的停止回执。");
                }
                else api.Cancel(item.Resource);
            }
            catch (Exception)
            {
                item.Mark(CleanupStatus.Failed, "请求未取得有效回执，执行结果未知；先回读，勿重复提交");
                journal.Save("清理请求异常 " + step);
                throw;
            }
            item.Mark(CleanupStatus.Pending, "百炼已接收，待查询终态");
            journal.Save("清理已请求 " + step);
        }

        internal void VerifyCleanup(Bailian api, string version, CleanupStep step, string recovered = null)
        {
            var item = Target(version, step);
            bool service = step == CleanupStep.StopService;
            Require(item.Operational && (item.Resource != null || !String.IsNullOrWhiteSpace(recovered)),
                "仅可查询训练或 MU。资源号未知请先在百炼核对并补录。");
            Require(item.Resource == (service ? State.Deployment : State.TaskId), "资源号与清单不一致。");
            try
            {
                ReadCloud(api, service, recovered);
            }
            catch (Exception)
            {
                journal.Refresh();
                if (State.Version == version && State.Revoked && State.Cleanup != null)
                {
                    var current = State.Cleanup.Find(step);
                    if (current != null && !current.Closed && current.Status != CleanupStatus.ManualPending)
                    {
                        current.Mark(CleanupStatus.Failed, "查询或资源匹配失败，不代表已清理；核对账号、地域和权限后再查询");
                        journal.Save("清理核验失败 " + step);
                    }
                }
                throw;
            }
            if (item.Closed) return;
            string status = service ? State.DeploymentState : State.Remote;
            bool pending = status == "STOPPING" || status == "CANCELING";
            bool requested = service ? State.StopRequested : State.CancelRequested;
            if (item.Status == CleanupStatus.ManualPending) return;
            if (pending) item.Mark(CleanupStatus.Pending, "云端处理中，请稍后核实");
            else if (status == "FAILED") item.Mark(CleanupStatus.Failed, "云端资源异常，联系百炼支持核实计费");
            else if (requested) item.Mark(CleanupStatus.Manual, "此前已申请，尚无终态；请稍后查询或联系百炼支持");
            else item.Mark(CleanupStatus.Check, "尚未结束，支持的状态可申请终止");
            journal.Save("清理回读 " + step);
        }
    }
}
