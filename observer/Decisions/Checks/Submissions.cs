#if DECISION_CHECKS
using System;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private static Verification Verify(Preview preview)
        {
            return new Verification { Target = preview.Target, ExactReadback = preview.Body, IdentityKnown = true,
                Authorized = true, TargetBound = true, LatestRound = true, EmptyInputBeforeFill = true,
                NoComposition = true, NoDialog = true, FocusVerified = true, MethodVerified = true,
                NoIntervention = true, DesktopExclusive = true, SpeakerVerified = true, DirectMentionVerified = true,
                PublicSourcesVerified = true, StillUnanswered = true, TailPosition = 42 };
        }

        private static Operation Begin(DecisionEngine engine, Preview preview, Guid id)
        {
            return engine.TryBegin(preview.Target, id, Verify(preview), Verify(preview));
        }

        private static Echo Bubble(Preview preview, Guid id)
        {
            return new Echo { Target = preview.Target, Operation = id, Body = preview.Body,
                FromSelf = true, Position = 43, Kind = EchoKind.NewSelfBubble };
        }

        private static void Submissions(string directory)
        {
            var time = new Clock();
            string path = System.IO.Path.Combine(directory, "submit");
            var crash = Key("interrupted", 1);
            Guid lost;
            using (var engine = new DecisionEngine(path, "review", time))
            {
                foreach (string chat in new[] { "ten", "two", "wait", "expire", "basis" })
                {
                    var target = Key(chat, 1);
                    engine.Observe(target, time.Live());
                    Expect(engine.Enable(target, time.Consent()), "允许问候");
                    int count = chat == "ten" ? 10 : chat == "two" ? 2 : 1;
                    for (int index = 0; index < count; index++)
                    {
                        target = Key(chat, index + 2);
                        var turn = time.Live();
                        if (chat == "basis")
                        {
                            turn.Topic = Topic.Faq; turn.Evidence = "v1";
                            turn.EvidenceUntilUtc = time.UtcNow.AddSeconds(5);
                        }
                        engine.Observe(target, turn);
                        var preview = engine.Present(target, Reply());
                        var intent = engine.Read(chat).Intent;
                        Expect(intent != Guid.Empty, "普通问答进入倒计时");
                        time.Advance(4.999);
                        Expect(Begin(engine, preview, intent) == null, "五秒前不可提交");
                        time.Advance(0.001);
                        if (chat == "wait" || chat == "expire" || chat == "basis")
                        {
                            time.Advance(chat == "wait" ? 60 : chat == "expire" ? 1800 : 0);
                            Expect(Begin(engine, preview, intent) == null && engine.Read(chat).Intent == Guid.Empty, "等待、凭据或托管过期");
                            continue;
                        }
                        var operation = Begin(engine, preview, intent);
                        Expect(operation != null && operation.Status == Stage.Submitting, "五秒提交");
                        Expect(Begin(engine, preview, intent) == null, "同轮互斥");
                        Expect(engine.ObserveEcho(Bubble(preview, intent)), "本人新增回显");
                        Expect(!engine.ObserveEcho(Bubble(preview, intent)) && engine.Present(target, Reply()) == null, "不重发");
                        if (chat == "ten") time.Advance(60);
                    }
                    if (count == 1) continue;
                    var over = Key(chat, count + 2);
                    engine.Observe(over, time.Live());
                    engine.Present(over, Reply());
                    Expect(engine.Read(chat).Status == Stage.Preview && engine.Read(chat).Intent == Guid.Empty, "滑窗和单次授权上限");
                }
                foreach (string chat in new[] { "failure", "timeout", "interrupted" })
                {
                    Stamp target = Key(chat, 1);
                    engine.Observe(target, time.Live());
                    var preview = engine.Present(target, Reply("第一行\n🙂"));
                    Expect(engine.Confirm(preview, Authority.Confirm) && !engine.Confirm(preview, Authority.Confirm), "双击");
                    var operation = Begin(engine, preview, engine.Read(chat).Intent);
                    Expect(operation != null, "确认提交");
                    var echo = Bubble(preview, operation.Id);
                    echo.Position = 42; Expect(!engine.ObserveEcho(echo), "同文旧气泡");
                    echo.Position = 43; echo.FromSelf = false; Expect(!engine.ObserveEcho(echo), "非本人");
                    echo.FromSelf = true; echo.Kind = EchoKind.Inconclusive;
                    Expect(!engine.ObserveEcho(echo), "输入框变空不能确认");
                    if (chat == "interrupted") break;
                    if (chat == "failure")
                    {
                        echo.Kind = EchoKind.FailureMarker;
                        Expect(engine.ObserveEcho(echo) && engine.Read(chat).Status == Stage.Failed, "明确失败");
                    }
                    else
                    {
                        time.Advance(9.999); Expect(engine.Read(chat).Status == Stage.Submitting, "仍在等待");
                        time.Advance(0.001); Expect(engine.Read(chat).Status == Stage.Unknown, "十秒未知");
                    }
                    Expect(!engine.ObserveEcho(Bubble(preview, operation.Id)) && engine.Present(target, Reply()) == null, "结果冻结");
                    Expect(engine.VerifyNotSent(target, operation.Id) && !engine.Confirm(preview, Authority.Confirm), "核实后不能复用");
                }
                lost = engine.History(crash.Chat)[0].Id;
            }
            using (var engine = new DecisionEngine(path, "review", time))
            {
                Expect(engine.Read(crash.Chat).Status == Stage.Unknown && engine.Present(crash, Reply()) == null, "重启不重发");
                Expect(engine.VerifyNotSent(crash, lost), "人工核实后解除");
            }
        }
    }
}
#endif
