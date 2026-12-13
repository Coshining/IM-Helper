#if DECISION_CHECKS
using System;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private sealed class Clock : IClock
        {
            public DateTime UtcNow { get; private set; }
            internal Clock() { UtcNow = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc); }
            internal void Advance(double seconds) { UtcNow = UtcNow.AddSeconds(seconds); }
            internal Incoming Live(string body = "你好")
            {
                Advance(0.001);
                return new Incoming { Origin = Origin.Live, WholeRound = body, Topic = Topic.Greeting,
                    ReceivedUtc = UtcNow, PublicGroupSourcesOnly = true, Semantic = Risk.Routine };
            }
            internal Grant Consent()
            {
                return new Grant { WindowStartUtc = UtcNow, WindowEndUtc = UtcNow.AddHours(1),
                    ExplicitSelection = true, ContinuousObservation = true, CanDetectIntervention = true,
                    Allowed = Topic.Greeting | Topic.Faq, GroupVisibilityAccepted = true };
            }
        }

        private static Stamp Key(string chat, int round, string speaker = null, string account = "review")
        {
            return new Stamp(account, chat, round, round, 1, 1, 1, speaker != null, speaker);
        }

        private static void Reviews(string directory)
        {
            var time = new Clock();
            int initial = 0, reminders = 0;
            var first = Key("one", 1);
            var second = Key("one", 2);
            var third = Key("one", 3);
            using (var engine = new DecisionEngine(directory, "review", time))
            {
                engine.Notification += notice => { throw new InvalidOperationException(); };
                engine.Notification += notice => {
                    if (notice.Text != "有一项决策需要你确认" || engine.Inbox().Length != 1) return;
                    if (notice.Reminder) reminders++; else initial++;
                };
                Expect(engine.Observe(first, time.Live()), "建立基线");
                Grant grant = time.Consent();
                grant.CanDetectIntervention = false;
                Expect(!engine.Enable(first, grant), "无法检测本人输入");
                Expect(engine.Enable(first, time.Consent()), "显式托管");
                Expect(engine.Read("one").ManagedUntilUtc == time.UtcNow.AddMinutes(30), "默认授权时长");
                var request = time.Live("订金能退吧？");
                request.Evidence = "虚构规则 v2 第三条"; request.SourceId = "rule2";
                engine.Observe(second, request);
                Preview old = engine.Present(second, Reply("我先核实"));
                Expect(initial == 1 && engine.Read("one").ManagedUntilUtc == default(DateTime), "先暂停后通知");
                var pending = engine.Inbox()[0];
                Expect(!engine.Confirm(old, Authority.Confirm) && engine.Confirm(old, Authority.PersonalApproval), "禁止普通确认重大事项");
                engine.Observe(third, time.Live("就这样定了？"));
                Expect(engine.Read("one").Intent == Guid.Empty && !engine.Confirm(old, Authority.PersonalApproval), "来信废弃批准");
                Expect(!engine.Resolve(pending, Choice.AlreadyHandled) && engine.Inbox()[0].Id == pending.Id, "更新待办版本");
                Preview edited = engine.Present(third, Reply("我先核实"));
                time.Advance(299); engine.Tick(); Expect(reminders == 0, "提醒不过早");
                time.Advance(1); engine.Tick(); Expect(reminders == 1, "五分钟提醒");
                time.Advance(300); engine.Tick();
                Expect(!engine.Confirm(edited, Authority.PersonalApproval) && reminders == 1, "十分钟过期不自动批准");
                engine.StopAll(Pause.Locked);
                Expect(engine.Read("one") == null && engine.Inbox().Length == 0, "锁屏隐藏");
            }
            using (var engine = new DecisionEngine(directory, "review", time))
            {
                Expect(engine.Inbox().Length == 1 && engine.Inbox()[0].Reminded && engine.Read("one").Preview == null, "恢复不补发");
                var recovered = engine.Inbox()[0];
                Expect(recovered.Question.Contains("订金") && recovered.Evidence == "虚构规则 v2 第三条" &&
                    recovered.InitialRound == 2 && recovered.PreviousRound == 2 && recovered.Target.Round == 3 &&
                    recovered.UpdatedUtc >= recovered.CreatedUtc && recovered.ApprovalScope.Contains("一次"), "重启保留原始决策和证据");
                Expect(engine.Resolve(engine.Inbox()[0], Choice.Defer) && engine.Inbox().Length == 1, "暂不处理");
                Expect(engine.Resolve(engine.Inbox()[0], Choice.RejectAndTakeOver) && engine.Inbox().Length == 0, "拒绝并接管");
                foreach (Mention mention in Enum.GetValues(typeof(Mention)))
                {
                    string chat = mention.ToString();
                    var baseline = Key(chat, 1, "a");
                    var current = Key(chat, 2, "a");
                    engine.Observe(baseline, time.Live());
                    Expect(engine.Enable(baseline, time.Consent()), "逐群托管");
                    var incoming = time.Live("@同名 你好"); incoming.Mention = mention;
                    engine.Observe(current, incoming);
                    engine.Present(current, Reply());
                    Expect((engine.Read(chat).Status == Stage.Countdown) == (mention == Mention.DirectVerified), "真实直接提及");
                    if (mention != Mention.DirectVerified) continue;
                    engine.Observe(Key(chat, 3, "b"), time.Live());
                    Expect(engine.Read(chat).Intent == Guid.Empty && engine.Inbox().Length == 1, "插话作废");
                }
                var target = Key("edit", 1);
                engine.Observe(target, time.Live());
                var prior = engine.Present(target, Reply());
                var changed = engine.Present(target, Reply("报价"));
                Expect(!engine.Confirm(prior, Authority.Confirm) && !engine.Confirm(changed, Authority.Confirm), "编辑后重审");
                Expect(engine.Present(target, Reply("验证码")) == null, "终稿硬阻断");
                var cited = Key("cited", 1);
                var question = time.Live("付款"); question.SourceId = "terms";
                engine.Observe(cited, question);
                var consent = engine.Present(cited, Reply());
                Expect(engine.Confirm(consent, Authority.PersonalApproval) && engine.RevokeSource(cited.Chat, "terms") &&
                    engine.Read(cited.Chat).Intent == Guid.Empty && engine.Present(cited, Reply()) == null, "撤销依据立即撤下批准");
            }
        }
    }
}
#endif
