using System;
using System.Linq;
using System.Windows.Forms;

namespace IMHelper.Learning
{
    internal sealed partial class TrainingPage
    {
        readonly ComboBox cleanupVersions = new ComboBox { Width = 395, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ListBox steps = new ListBox { Width = 610, Height = 155, HorizontalScrollbar = true };
        readonly TextBox detail = Box(154, true), receipt = Box();
        Button endRemote, refreshRemote, submitManual, verifyManual, recordFailure, archive;
        CleanupBatch[] batches = new CleanupBatch[0];

        void CleanupPage()
        {
            var area = Page("5  撤销与清理");
            Note(area, "阿里云百炼 · 北京。撤销只停用本地版本；训练、MU 费用及云端文件须另行核实。停止 MU 不会删除部署。");
            archive = ButtonFor("归档已核实清单", ClearCloud);
            Commands(area, ButtonFor("读取本机记录", () => { LoadStore(); Display(); }), ButtonFor("撤销并清理本地", Revoke), archive);
            Field(area, "当前与历史版本", cleanupVersions);
            area.Controls.Add(steps);
            area.Controls.Add(detail);
            refreshRemote = ButtonFor("回读云端状态", () => CloudAction(false));
            endRemote = ButtonFor("申请终止", () => CloudAction(true));
            Commands(area, refreshRemote, endRemote);
            Note(area, "API Key 与待补录资源号使用「百炼任务」所填值。未提供删除接口核验的项目，请在同一账号和业务空间按资源号操作。无删除入口请提交工单，缺少回执、权限不足或仅搜索不到均不能确认为已删除。");
            receipt.MaxLength = 64;
            Field(area, "工单或回执编号", receipt);
            submitManual = ButtonFor("登记本人已申请", () => ManualAction(CleanupStatus.ManualPending));
            verifyManual = ButtonFor("登记本人已核实", () => ManualAction(CleanupStatus.Verified));
            recordFailure = ButtonFor("记录人工核实失败", () => ManualAction(CleanupStatus.Failed));
            Commands(area, submitManual, verifyManual, recordFailure);
            cleanupVersions.SelectedIndexChanged += delegate { ListSteps(); };
            steps.SelectedIndexChanged += delegate { ShowStep(); };
            ShowStep();
        }

        static string StepName(CleanupStep step)
        {
            switch (step)
            {
                case CleanupStep.EndJob: return "终止训练";
                case CleanupStep.StopService: return "停止 MU";
                case CleanupStep.Deployment: return "删除部署";
                case CleanupStep.Model: return "删除模型产物";
                case CleanupStep.JobRecord: return "清理调优任务记录";
                case CleanupStep.TrainingFile: return "删除训练文件";
                case CleanupStep.ValidationFile: return "删除验证文件";
                default: throw new ArgumentOutOfRangeException("step");
            }
        }

        static string StepStatus(CleanupStatus value)
        {
            switch (value)
            {
                case CleanupStatus.Check: return "待查询";
                case CleanupStatus.Pending: return "已请求，待回读";
                case CleanupStatus.Confirmed: return "云端已确认";
                case CleanupStatus.Manual: return "需人工处理";
                case CleanupStatus.ManualPending: return "本人已申请，待核验";
                case CleanupStatus.Verified: return "本人已核验";
                default: return "失败，待复核";
            }
        }

        static string Instructions(CleanupStep step)
        {
            switch (step)
            {
                case CleanupStep.EndJob: return "查询调优任务，运行中可申请取消。若已产出模型，请核对产物号并另行删除。";
                case CleanupStep.StopService: return "查询 MU，运行或扩缩中可申请停止。回读 STOPPED 后另查账单与停费时间。";
                case CleanupStep.Deployment: return "停止 MU 后，在模型部署列表核对部署号与模型，删除部署并查操作结果。";
                case CleanupStep.Model: return "先删除部署，再在调优模型列表按版本核对、删除模型和中间产物。删除不会保证逐条遗忘。";
                case CleanupStep.JobRecord: return "在调优任务列表核对任务号、模型产物和关联文件，清理记录或提交工单，并核实保留期限。";
                default: return "在文件管理中按文件号及上传时间核对用途，确认无其他任务依赖后删除，核对操作回执。";
            }
        }

        void ShowCleanup()
        {
            var state = Current();
            var history = state.Archives.AsEnumerable().Reverse();
            batches = state.Cleanup == null ? history.ToArray() : new[] { state.Cleanup }.Concat(history).ToArray();
            cleanupVersions.Items.Clear();
            foreach (var batch in batches)
                cleanupVersions.Items.Add((batch.ArchivedAt == null ? "已撤销 " : "已归档 ") + batch.Version.Substring(0, Math.Min(batch.Version.Length, 12)) + " · " + batch.RevokedAt);
            if (batches.Length > 0) cleanupVersions.SelectedIndex = 0;
            else ListSteps();
        }

        CleanupBatch SelectedBatch()
        {
            int index = cleanupVersions.SelectedIndex;
            return index >= 0 && index < batches.Length ? batches[index] : null;
        }

        CleanupItem SelectedItem()
        {
            var batch = SelectedBatch();
            return batch == null ? null : batch.Items.ElementAtOrDefault(steps.SelectedIndex);
        }

        void ListSteps()
        {
            var batch = SelectedBatch();
            steps.Items.Clear();
            if (batch != null)
            {
                foreach (var item in batch.Items)
                    steps.Items.Add(StepName(item.Step) + " · " + StepStatus(item.Status) + " · " + (item.Resource ?? "编号待核实"));
                int pending = batch.Items.FindIndex(item => !item.Closed);
                if (steps.Items.Count != 0) steps.SelectedIndex = Math.Max(0, pending);
            }
            ShowStep();
        }

        void ShowStep()
        {
            var batch = SelectedBatch();
            var item = SelectedItem();
            bool current = batch != null && batch.ArchivedAt == null;
            bool editable = current && item != null && !item.Closed;
            archive.Enabled = current && batch.Items.All(entry => entry.Closed);
            refreshRemote.Enabled = editable && item.Operational;
            endRemote.Enabled = refreshRemote.Enabled && item.Resource != null && item.Status == CleanupStatus.Check;
            endRemote.Text = item != null && item.Step == CleanupStep.StopService ? "申请停止 MU" : "申请取消训练";
            submitManual.Enabled = recordFailure.Enabled = receipt.Enabled = editable;
            verifyManual.Enabled = editable && item.Status == CleanupStatus.ManualPending;
            receipt.Text = item == null ? "" : item.Receipt;
            receipt.ClearUndo();
            detail.Text = batch == null ? "暂无撤销记录。" : "版本 " + batch.Version + "\r\n本机已清理：" + batch.RevokedAt +
                (item == null ? "\r\n本批无已知云端提交。" : "\r\n" + StepName(item.Step) + " · " + (item.Resource ?? "编号未知，请按授权记录、地域、时间和工单核实") +
                "\r\n" + item.Updated + " · " + item.Result + "\r\n" + Instructions(item.Step));
        }

        void CloudAction(bool request)
        {
            var item = SelectedItem();
            string version = SelectedBatch().Version;
            string recovered = repair.Text.Trim();
            string action = request ? StepName(item.Step) : "查询云端状态";
            Request(action + "？仅发送对应资源编号。\n" + (item.Resource ?? recovered) + "\n版本 " + version,
                api => {
                    if (request) flow.RequestCleanup(api, version, item.Step);
                    else flow.VerifyCleanup(api, version, item.Step, recovered);
                });
        }

        void ManualAction(CleanupStatus result)
        {
            var item = SelectedItem();
            string version = SelectedBatch().Version;
            string proof = receipt.Text.Trim();
            string question = result == CleanupStatus.Verified ? "本人已核实该项已完成或确无对应资源，且有最终回执？" : "确认登记本项状态？";
            if (!Ask(question + "\n" + StepName(item.Step) + " · " + (item.Resource ?? "资源号未知") + "\n" + StepStatus(result) + "\n只登记本机，不发送请求。")) return;
            flow.Manual(version, item.Step, item.Resource, proof, result);
            Display();
        }
    }
}
