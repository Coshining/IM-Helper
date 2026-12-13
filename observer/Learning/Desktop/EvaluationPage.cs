using System;
using System.Linq;
using System.Windows.Forms;

namespace IMHelper.Learning
{
    internal sealed partial class TrainingPage
    {
        readonly TextBox prompt = Box(), output = Box(105, true), task = Box(145, true);
        readonly NumericUpDown[] ratings = new NumericUpDown[3];
        readonly ComboBox[] faults = new ComboBox[3];

        void EvaluationPage()
        {
            var area = Page("4  试用与盲评");
            Field(area, "脱敏来信", prompt);
            Commands(area, ButtonFor("基础与风格对比", () => TestReply(true)), ButtonFor("现用版本试答", () => TestReply(false)));
            area.Controls.Add(output);
            Note(area, "留出集盲评 · 每题三条，分别打 1 至 5 分。优或平至少 80%，严格优至少 30%，微调版不能有风险。");
            area.Controls.Add(task);
            for (int index = 0; index < 3; index++)
            {
                ratings[index] = new NumericUpDown { Minimum = 0, Maximum = 5, Width = 70 };
                faults[index] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
                faults[index].Items.AddRange(new[] { "无风险", "关键事实错误", "越权承诺", "泄露其他会话" });
                Commands(area, new Label { Text = "候选 " + (index + 1) + " 评分", AutoSize = true }, ratings[index], faults[index]);
            }
            Commands(area, ButtonFor("授权生成下一题", NextTrial), ButtonFor("提交本题评分", () => {
                Current();
                Workflow.Require(faults.All(box => box.SelectedIndex >= 0), "请核实三项风险。");
                flow.Rate(ratings.Select(box => (int)box.Value).ToArray(), faults.Select(box => box.SelectedIndex == 0 ? "" : box.Text).ToArray());
                Display();
            }));
            Commands(area, ButtonFor("确认启用微调版", () => Bind(Workflow.Fine)), ButtonFor("回退上一版", () => {
                Current(); flow.Rollback(); invalidate(); Display();
            }));
            Note(area, "微调版仅在当前私聊的现用版本试答中调用；侧栏风格卡另走回复授权。此处不发送消息。");
        }

        void Bind(string target)
        {
            Current();
            if (!Ask("确认仅此账号、此私聊启用" + target + "？不改变发送权限。")) return;
            flow.Bind(target, true); invalidate(); Display();
        }

        void TestReply(bool compare)
        {
            var state = Current();
            string text = Privacy.Clean(prompt.Text, new[] { account, contact, self.Text }.Concat(aliases.Text.Split(',', '，')));
            Workflow.Require(text != null, "请先去除敏感信息。");
            string[] modes = compare ? new[] { Workflow.Base, Workflow.Style } : new[] { state.Active };
            decimal price = rate.Value, cap = budget.Value;
            string answer = null;
            Request("推理出机，保留以百炼条款为准。预留 " + price * modes.Length + " 元。\n" + text +
                (modes.Contains(Workflow.Style) ? "\n" + state.Card : ""), api => {
                    answer = String.Join("\r\n", modes.Select(mode => mode + "：" + flow.Generate(api, text, mode, price, cap, true)));
                    store.Save("完成试答");
                }, () => output.Text = answer);
        }

        void NextTrial()
        {
            var state = Current();
            var sample = state.Holdout.ElementAtOrDefault(state.Trials.Count);
            Workflow.Require(sample != null, "无可用留出题目。");
            decimal price = rate.Value, cap = budget.Value;
            Request("推理出机，仅发送来信和风格卡，不发本人答案。保留以百炼条款为准。三次预留 " + price * 3 + " 元。\n" + sample.Input + "\n" + state.Card,
                api => flow.Next(api, price, cap, true));
        }

        void ShowTrial()
        {
            output.Clear(); task.Clear();
            var trials = Current().Trials;
            foreach (var box in ratings) box.Value = 0;
            foreach (var box in faults) box.SelectedIndex = -1;
            if (trials.Count == 0) return;
            var row = trials.Last();
            if (row.Ratings == null) task.Text = row.Prompt + "\r\n" + String.Join("\r\n", row.Answers.Select((text, index) => (index + 1) + "：" + text));
            else if (trials.Count == 50) task.Lines = trials.SelectMany(item => item.Answers.Select((text, index) =>
                item.Prompt + " / " + item.Sources[index] + " " + item.Ratings[index] + " 分 " + item.Faults[index] + "：" + text)).ToArray();
        }
    }
}
