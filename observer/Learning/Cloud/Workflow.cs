using System;
using System.Linq;

namespace IMHelper.Learning
{
    internal sealed partial class Workflow
    {
        readonly Journal journal;
        internal Record State { get { return journal.State; } }
        internal Workflow(Journal store) { journal = store; }

        internal static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        internal void Accept(Samples samples, string source, string card)
        {
            Require(State.Version == null, "请先撤销上批并核实云端清理。");
            Require(card != null && Privacy.Clean(card) == card, "请核对风格卡内容并脱敏。");
            State.Owner = journal.Scope == null ? null : journal.Scope.Approve(samples);
            State.Source = source;
            State.Items = samples.Items.Select(sample => new Sample { Input = sample.Input, Reply = sample.Reply,
                Origin = sample.Origin, Set = sample.Set }).ToList();
            State.Version = Privacy.Hash(Convert.ToBase64String(Bailian.Json(State.Items)));
            State.Card = card;
            State.Stage = "本地批准，未上传";
            journal.Save("批准本地样本");
        }

        void Begin(string intent)
        {
            Require(State.Pending == null && !State.Revoked, "已有未知请求或已撤销，禁止重复提交。");
            State.Pending = intent;
            State.Stage = "结果未知，先到百炼核实";
            journal.Save(intent);
        }

        void Complete(string stage)
        {
            State.Pending = null;
            State.Stage = stage;
            if (State.Revoked) State.Cleanup.Sync(State);
            journal.Save(stage);
        }

        internal void Submit(Bailian api, bool consent, decimal quote, decimal limit)
        {
            Require(consent && !State.Revoked && State.Version != null && State.TaskId == null && State.Pending == null,
                "未获授权、已有任务或提交结果未知。不得重提。");
            Require(State.Items.Count(item => item.Set == Samples.Train) > 32 && State.Items.Any(item => item.Set == Samples.Validation) && State.Holdout.Count() == 50,
                "批次 32，训练须超过 32 条，需独立验证集及本产品 50 条留出集。建议上千条训练样本。");
            Require(quote >= State.Estimate, "训练预留不足。");
            if (State.TrainCost == 0) { State.Reserve(quote, limit); State.TrainCost = quote; }
            if (State.Training == null)
            {
                Begin("授权上传训练");
                State.Training = api.UploadSet(State.Items, Samples.Train);
                Complete("已上传训练");
            }
            if (State.Validation == null)
            {
                Begin("授权上传验证");
                State.Validation = api.UploadSet(State.Items, Samples.Validation);
                Complete("已上传验证");
            }
            Begin("授权创建训练");
            State.TaskId = Bailian.Id(api.Train(State.Training, State.Validation).job_id);
            Complete("云端已接收，待查询");
        }

        internal void Query(Bailian api, string recovered = null)
        {
            bool service = State.Deployment != null || State.Pending == "授权部署";
            if (State.Revoked)
            {
                VerifyCleanup(api, State.Version, service ? CleanupStep.StopService : CleanupStep.EndJob, recovered);
                return;
            }
            ReadCloud(api, service, recovered);
        }

        void ReadCloud(Bailian api, bool service, string recovered)
        {
            if (service)
            {
                string id = Bailian.Id(State.Deployment ?? recovered);
                Output result = api.Service(id);
                Require(result.deployed_model == id && result.model_name == State.Model, "部署与版本不匹配。");
                State.Deployment = id;
                State.DeploymentState = result.status;
                State.ServiceReadback = Guid.NewGuid();
                if (result.status == "STOPPED") State.Started = 0;
                if (!State.Ready && State.Active == Fine) { State.Active = State.Prior ?? Base; State.Prior = null; }
                Complete(result.status == "STOPPED" ? "已停止部署" : State.StopRequested ? "停止待确认" : result.status == "RUNNING" ? "运行中" : "部署状态待核实");
                return;
            }
            Require(State.TaskId != null || State.Pending == "授权创建训练", "没有可查询的任务。上传结果未知时需手工清理。");
            string job = Bailian.Id(State.TaskId ?? recovered);
            Output current = api.Job(job);
            Require(current.job_id == job && current.model == Bailian.BaseModel, "任务号或基础模型不匹配。");
            if (State.TaskId == null) Require(current.training_datasets != null && current.validation_datasets != null &&
                current.training_datasets.Single().file_id == State.Training && current.validation_datasets.Single().file_id == State.Validation,
                "补录任务号对应的文件与本批不一致。");
            State.TaskId = job;
            State.Remote = current.status;
            State.TaskReadback = Guid.NewGuid();
            State.Tokens = current.usage ?? State.Tokens;
            switch (current.status)
            {
                case "SUCCEED": case "SUCCEEDED": State.Model = Bailian.Id(current.finetuned_output); Complete("已产出模型，待确认部署费用"); break;
                case "CANCELED": case "CANCELLED": Complete("已取消"); break;
                case "FAILED": Complete("训练失败，请核对控制台原因"); break;
                case "RUNNING": Complete(State.CancelRequested ? "取消待确认" : "训练中"); break;
                case "CANCELING": Complete("取消待确认"); break;
                case "QUEUING": case "PENDING": Complete(State.CancelRequested ? "取消待确认" : "云端排队"); break;
                default: Complete("状态未知，请核实"); break;
            }
        }

        internal void Cancel(Bailian api)
        {
            if (State.Revoked) { RequestCleanup(api, State.Version, CleanupStep.EndJob); return; }
            Require(State.TaskId != null && State.Model == null && State.Remote == "RUNNING" && !State.CancelRequested, "先查询，只有运行中的训练可取消一次。");
            State.CancelRequested = true;
            State.Stage = "取消待确认";
            journal.Save("申请取消");
            api.Cancel(State.TaskId);
        }

        internal void Deploy(Bailian api, bool consent, string template, int capacity, decimal hourly, decimal limit)
        {
            Require(consent && !State.Revoked && State.Model != null && State.Deployment == null && State.Pending == null && capacity > 0,
                "须有已产出模型、无现有部署并单独确认部署费用。");
            Bailian.Id(template);
            State.Reserve(hourly, limit);
            State.Hourly = hourly;
            State.Started = DateTime.UtcNow.Ticks;
            Begin("授权部署");
            State.Deployment = Bailian.Id(api.Deploy(State.Model, template, capacity).deployed_model);
            Complete("部署中");
        }

        internal void Stop(Bailian api)
        {
            if (State.Revoked) { RequestCleanup(api, State.Version, CleanupStep.StopService); return; }
            Require(!State.StopRequested && State.Deployment != null && (State.DeploymentState == "RUNNING" || State.DeploymentState == "SCALING"), "请先查询，只有运行中或扩缩中的 MU 可停止一次。");
            State.StopRequested = true;
            State.Stage = "停止待确认";
            if (State.Active == Fine) { State.Active = State.Prior ?? Base; State.Prior = null; }
            journal.Save("申请停止部署");
            api.Stop(State.Deployment);
        }

    }
}
