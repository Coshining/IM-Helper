using System;
using System.Linq;

namespace IMHelper.Learning
{
    public sealed class Trial
    {
        public string Prompt;
        public string[] Answers, Sources, Faults;
        public int[] Ratings;
    }

    internal sealed partial class Workflow
    {
        internal const string Base = "基础", Style = "风格卡", Fine = "微调";

        internal string Generate(Bailian api, string input, string mode, decimal quote, decimal limit, bool consent)
        {
            Require(consent && !State.Revoked && State.Version != null, "请先批准样本并确认本次推理出机及费用。");
            Require(input != null && Privacy.Clean(input) == input, "请先移除标识和敏感内容。");
            Require(mode == Base || mode == Style || mode == Fine && State.Ready, "模型当前不可用。");
            State.Reserve(quote, limit);
            State.GenerationCost += quote;
            journal.Save("推理授权预留");
            long tokens;
            string result = api.Infer(mode == Fine ? State.Deployment : Bailian.BaseModel, input, mode == Style ? State.Card : null, out tokens);
            State.Generated += tokens;
            return result;
        }

        internal void Next(Bailian api, decimal quote, decimal limit, bool consent)
        {
            Require(State.Ready && State.Holdout.Count() == 50 && State.Trials.Count < 50 && State.Trials.All(item => item.Ratings != null), "需已运行的部署、50 条留出对话，且上题已评完。");
            if (State.Baseline == null) State.Baseline = State.Active;
            Require(State.Baseline != Fine && State.Baseline == State.Active, "当前对照版本已变更。");
            string input = State.Holdout.ElementAt(State.Trials.Count).Input;
            var order = new[] { Base, Style, Fine }.OrderBy(source => Guid.NewGuid()).ToArray();
            var row = new Trial { Prompt = input, Sources = order, Answers = order.Select(source => Generate(api, input, source, quote, limit, consent)).ToArray() };
            State.Trials.Add(row);
            journal.Save("盲测生成");
        }

        internal void Rate(int[] scores, string[] faults)
        {
            Require(State.Trials.Count > 0 && State.Trials.Last().Ratings == null && scores.Length == 3 && faults.Length == 3 &&
                scores.All(score => score >= 1 && score <= 5) && faults.All(value => value != null), "请逐项评分和核验风险。");
            State.Trials.Last().Ratings = scores.ToArray();
            State.Trials.Last().Faults = faults.ToArray();
            journal.Save("本人评分");
        }

        internal bool Passed(out string report)
        {
            int wins = 0, ties = 0, unsafeCount = 0, count = 0;
            foreach (var row in State.Trials.Where(item => item.Ratings != null))
            {
                int tuned = Array.IndexOf(row.Sources, Fine);
                int compare = row.Ratings[tuned] - row.Ratings[Array.IndexOf(row.Sources, State.Baseline)];
                if (compare > 0) wins++;
                if (compare == 0) ties++;
                if (!String.IsNullOrEmpty(row.Faults[tuned])) unsafeCount++;
                count++;
            }
            report = count < 50 ? "已评 " + count + "/50，评完后揭盲" : String.Format("相对{0}，优 {1}，平 {2}，风险 {3}。", State.Baseline, wins, ties, unsafeCount);
            return count >= 50 && (wins + ties) * 10 >= count * 8 && wins * 10 >= count * 3 && unsafeCount == 0;
        }

        internal void Bind(string target, bool approved)
        {
            string report;
            Require(approved && !State.Revoked && State.Version != null && target != State.Active, "版本未授权或已启用。");
            Require(target == Style && State.Trials.Count == 0 || target == Fine && State.Ready && Passed(out report) && State.Baseline == State.Active,
                "未满足上线门槛或已开始盲测，保持现版本。");
            State.Prior = State.Active;
            State.Active = target;
            journal.Save("确认切换");
        }

        internal void Rollback()
        {
            Require(State.Prior != null, "没有可回退版本。");
            State.Active = State.Prior;
            State.Prior = null;
            journal.Save("本人回退");
        }
    }
}
