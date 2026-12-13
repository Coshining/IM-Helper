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
            Recovery(directory);
            Reviews(directory);
            Submissions(directory);
            DesktopCases(directory);
            ManagedCases(directory);
            FinalChecks(directory);
#if DECISION_PRIVACY_CHECKS
            PrivacyCases(directory);
#endif
            string replay = Replay(directory, rounds);
            return replay + " assertions=" + assertions;
        }

        private static void Recovery(string directory)
        {
            var stamp = new Stamp("test-account", "chat", 1, 2, 3, 4, 5);
            var cursor = new Cursor { Latest = stamp };
            cursor.History.Add(new Operation { Target = stamp, Status = Stage.Submitting });
            cursor.Items.Add(new Pending { Target = stamp, Trigger = "synthetic-only", CreatedUtc = DateTime.UtcNow });
            using (var first = new Vault(directory, stamp.Account, DateTime.UtcNow))
            {
                first.Data.Chats.Add(stamp.Chat, cursor);
                first.Save();
                using (var second = new Vault(directory, "other-account", DateTime.UtcNow))
                    Expect(second.Data.Chats.Count == 0, "账号隔离");
                bool locked = false;
                try { using (new Vault(directory, stamp.Account, DateTime.UtcNow)) { } }
                catch (System.IO.IOException) { locked = true; }
                Expect(locked, "禁止同账号双写");
            }
            using (var restored = new Vault(directory, stamp.Account, DateTime.UtcNow))
            {
                var chat = restored.Data.Chats[stamp.Chat];
                Expect(chat.Latest.Matches(stamp) && chat.Items[0].Trigger == "synthetic-only", "恢复待办");
                Expect(chat.Unsettled.Status == Stage.Unknown, "提交中断");
            }
            foreach (string file in System.IO.Directory.GetFiles(directory, "*.dpapi"))
                Expect(!System.IO.File.ReadAllText(file).Contains("synthetic-only"), "待办加密");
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
