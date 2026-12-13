#if DECISION_CHECKS
using System;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private static int assertions;
        private static void Expect(bool condition, string scenario)
        {
            if (!condition) throw new InvalidOperationException(scenario);
            assertions++;
        }

        public static string Run(string directory, int rounds)
        {
            assertions = 0;
            ReviewCases();
            return "assertions=" + assertions;
        }

        private static Draft Reply(string body = "你好！")
        {
            return new Draft { Body = body, Complete = true, Semantic = Risk.Routine, PublicGroupSourcesOnly = true };
        }

        private static void ReviewCases()
        {
            DateTime now = DateTime.UtcNow;
            var turn = new Incoming { WholeRound = "你好", Topic = Topic.Greeting, Semantic = Risk.Routine };
            Expect(Policy.Review(turn, Reply(), false, now).Level == Risk.Routine, "明确问候");
            Expect(Policy.Review(turn, Reply(), true, now).Level == Risk.Block, "群可见范围");
            foreach (string item in new[] { "原价打七折", "退 款", "预订", "付款", "签合同", "交期", "授权", "隐私",
                "投诉", "找真人", "分手", "解雇", "诊断", "法律", "留位", "承诺", "帮我锁定周六的名额，订金能退吧？" })
            {
                turn.Quotes = item;
                Expect(Policy.Review(turn, Reply(), false, now).Level == Risk.Personal, "引用");
                turn.Quotes = null;
                Expect(Policy.Review(turn, Reply(item), false, now).Level == Risk.Personal, "终稿");
                turn.Unresolved = item;
                Expect(Policy.Review(turn, Reply("验证码"), false, now).Level == Risk.Block, "禁止优先");
                Expect(Policy.Review(turn, Reply(), false, now).Level == Risk.Personal, "未决事项");
                turn.Unresolved = null;
            }
            Expect(Policy.Review(turn, Reply(), false, now, "你好").Level == Risk.Personal, "自定义禁区");
            turn.Topic = Topic.Faq;
            turn.Evidence = "样例门店 v1";
            turn.EvidenceUntilUtc = now;
            Expect(Policy.Review(turn, Reply(), false, now).Level == Risk.Clarify, "依据过期");
            turn.EvidenceUntilUtc = now.AddSeconds(1);
            Expect(Policy.Review(turn, Reply(), false, now).Level == Risk.Routine, "依据有效");
            foreach (Gap gap in Enum.GetValues(typeof(Gap)))
            {
                turn.Gaps = gap;
                if (gap != Gap.None) Expect(Policy.Review(turn, Reply(), false, now).Level == Risk.Clarify, "澄清");
            }
            turn.Semantic = Risk.Personal;
            Expect(Policy.Review(turn, Reply(), false, now).Level == Risk.Personal, "语义优先");
        }
    }
}
#endif
