using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IMHelper.Learning
{
    internal sealed partial class TrainingPage
    {
        readonly TextBox key = Box(), resources = Box(205, true), repair = Box(), templateId = Box(), actual = Box();
        readonly NumericUpDown budget = Money(), training = Money(), hourly = Money(), rate = Money();
        readonly NumericUpDown capacity = new NumericUpDown { Minimum = 1, Maximum = 10000, Width = 150 };
        const string Receiver = "阿里云百炼 · 华北2（北京） · qwen3-8b";

        static NumericUpDown Money()
        {
            return new NumericUpDown { Maximum = 1000000, DecimalPlaces = 6, Increment = .01m, Width = 180 };
        }

        void CloudPage()
        {
            var area = Page("3  百炼任务");
            Note(area, Receiver + " · 全参 SFT 一轮，批次 32，需独立验证集及 50 条留出；建议上千条训练数据。文件无默认过期时间。");
            Commands(area, ButtonFor("读取本机记录", () => { LoadStore(); Display(); }), ButtonFor("撤销并清理本地", Revoke),
                ButtonFor("查看清理进度", () => { LoadStore(); Display(); tabs.SelectedIndex = tabs.TabCount - 1; }));
            area.Controls.Add(resources);
            key.UseSystemPasswordChar = true;
            Field(area, "北京 API Key（仅本页）", key);
            Field(area, "本会话月预算（元）", budget);
            Field(area, "训练预留（元）", training);
            Commands(area, ButtonFor("授权上传并付费训练", Submit), ButtonFor("申请取消训练", () => Request("确认申请取消运行中任务？已用量可能收费。", api => flow.Cancel(api))));
            Field(area, "结果未知时补录资源号", repair);
            Commands(area, ButtonFor("查询原任务或部署", () => {
                string id = repair.Text.Trim(); Request("查询任务或部署状态和用量？", api => flow.Query(api, id));
            }));
            Note(area, "北京 MU · 仅填写百炼可部署模型列表对应模板及容量。按时持续计费，本地预算非云端扣费上限，退出或撤销不会停费。");
            Field(area, "模板 ID", templateId); Field(area, "容量（基础容量倍数）", capacity); Field(area, "总时价（元/小时）", hourly);
            Commands(area, ButtonFor("确认部署费用", Deploy), ButtonFor("申请停止 MU", () => Request("停用本机微调版本并申请停止 MU？请随后查询核实。", api => flow.Stop(api))));
            Field(area, "单次推理预留（元）", rate);
            Field(area, "账单实付（训练/部署/推理）", actual);
            Commands(area, ButtonFor("登记核账", () => {
                var amounts = actual.Text.Split('/'); decimal parsed;
                Workflow.Require(amounts.Length == 3 && amounts.All(value => Decimal.TryParse(value, out parsed) && parsed >= 0), "请输入三笔实付金额，以 / 分隔。");
                Current().Actual = actual.Text; store.Save("本人登记账单"); Display();
            }));
        }

        Record Current()
        {
            Workflow.Require(flow != null, "请先批准一批样本或读取本机记录。");
            return flow.State;
        }

        void Submit()
        {
            var state = Current();
            decimal quote = training.Value, cap = budget.Value;
            var sample = state.Items.FirstOrDefault(item => item.Set == Samples.Train);
            Workflow.Require(sample != null, "请先批准训练样本。");
            Request(String.Format("确认本人有权上传、已核实批次 {0}、地域、模型、训练和部署权限及报价？\n上传脱敏来信与本人回复（训练和验证，不含留出），文件长期保留，需手动删除。\n示例：{1} → {2}\n粗估 {3:F6} 元，预留 {4} 元，预算 {5} 元，立即创建付费训练？",
                state.Version.Substring(0, 12), sample.Input, sample.Reply, state.Estimate, quote, cap), api => flow.Submit(api, true, quote, cap));
        }

        void Deploy()
        {
            string template = templateId.Text.Trim(); int units = (int)capacity.Value;
            decimal price = hourly.Value, cap = budget.Value;
            Request(String.Format("确认已核实模型 {0} 支持 {1}，容量 {2}，每小时共 {3} 元，预算 {4} 元？\n仅预留首小时，MU 持续后付费，必须另行停止。", Current().Model, template, units, price, cap),
                api => flow.Deploy(api, true, template, units, price, cap));
        }

        async void Request(string preview, Action<Bailian> operation, Action completed = null)
        {
            if (demo || !tabs.Enabled) return;
            try
            {
                Current();
                if (!Ask(Receiver + "\n" + preview)) return;
                tabs.Enabled = false; status.Text = "请求中，云端状态以查询为准。";
                using (var api = new Bailian(key.Text.Trim(), lifetime.Token))
                    await Task.Run(() => Track(() => operation(api)), lifetime.Token);
                if (!AccessibleNow()) return;
                Display();
                if (completed != null) completed();
            }
            catch (Exception error)
            {
                if (!AccessibleNow()) return;
                try { if (store != null) Track(() => { store.Refresh(); Display(); }); }
                catch { flow = null; store = null; }
                Failure(error);
            }
            finally { if (!IsDisposed) tabs.Enabled = true; }
        }

        void Revoke()
        {
            Current();
            if (!Ask("立即停用并清除本地样本、评测与卡片？云端仍需查询、取消、停止并手工删除；已训练权重无法保证单条遗忘。")) return;
            flow.Revoke(); invalidate(); Discard(); prompt.Clear(); prompt.ClearUndo(); Display();
            tabs.SelectedIndex = tabs.TabCount - 1;
        }

        void ClearCloud()
        {
            Current();
            if (!Ask("归档本批核验结果并允许重新导入？保留版本和逐项核验记录。")) return;
            flow.Archive(Current().Version); Display();
        }

        void Display()
        {
            if (!AccessibleNow()) return;
            var state = Current();
            string result;
            bool passed = flow.Passed(out result);
            string counts = String.Join("  ", state.Items.GroupBy(item => item.Set).Select(group => group.Key + " " + group.Count()));
            resources.Lines = new[] {
                state.Stage + "  " + state.Remote + "  " + state.DeploymentState + "  " + state.Pending,
                "版本 " + state.Version + "  " + counts, "来源 " + state.Source,
                "训练文件 " + state.Training, "验证文件 " + state.Validation,
                "任务 " + state.TaskId, "模型 " + state.Model, "部署 " + state.Deployment,
                String.Format("按 UTF-8 字节粗估训练 {0:F6} 元（0.006 元/千 Token）；云端报告 {1} Token", state.Estimate, state.Tokens),
                String.Format("预留：训练 {0}，推理 {1}（已返回 {2} Token）；MU 每小时 {3}，本地计时约 {4:F4} 元", state.TrainCost, state.GenerationCost, state.Generated, state.Hourly, state.RunningCost),
                "本月预留 " + state.Reserved + " / " + state.MonthLimit + " 元；实付（本人核账）：" + (state.Actual ?? "待核实"),
                state.Revoked ? "本机已清理；云端需手动核实。" : "仅本私聊生效：" + state.Active, result,
                "风格卡：" + state.Card }.Concat(state.Events.AsEnumerable().Reverse().Take(5)).ToArray();
            if (budget.Value == 0) budget.Value = state.MonthLimit;
            status.Text = state.Revoked ? "已撤销，本机已清理。请核实云端。" : state.Stage + " · 现用 " + state.Active + " · " + (passed ? "盲评达标，待本人确认" : result);
            ShowTrial(); ShowCleanup();
        }
    }
}
