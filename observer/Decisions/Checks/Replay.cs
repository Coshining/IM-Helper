#if DECISION_CHECKS
using System;
using System.Collections.Generic;
using System.IO;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private static string Replay(string directory, int rounds)
        {
            var clock = new Clock();
            var ids = new HashSet<Guid>();
            var path = Path.Combine(directory, "replay");
            int accepted = 0, rejected = 0;
            using (var left = new DecisionEngine(path, "left", clock))
            using (var right = new DecisionEngine(path, "right", clock))
            {
                for (int index = 0; index < rounds; index++)
                {
                    int branch = index % 32;
                    bool valid = branch >= 26;
                    bool primary = (index / 3) % 2 == 0;
                    var engine = primary ? left : right;
                    var other = primary ? right : left;
                    string account = primary ? "left" : "right";
                    string chat = "room" + index % 3;
                    int round = index * 3 + 1;
                    Stamp target = Key(chat, round, "member", account);
                    var incoming = clock.Live();
                    incoming.Mention = Mention.DirectVerified;
                    Expect(engine.Observe(target, incoming), "接收新轮次");
                    Expect(!other.Observe(target, incoming), "账号隔离");
                    Preview view = engine.Present(target, Reply("您好\n🙂"));
                    Expect(engine.Confirm(view, Authority.Confirm), "模拟本人确认事件");
                    Guid id = engine.Read(chat).Intent;
                    Expect(ids.Add(id) && id != Guid.Empty, "唯一操作号");
                    Expect(!other.Confirm(view, Authority.Confirm) && !engine.Confirm(view, Authority.Confirm), "重复确认");
                    var host = Verify(view);
                    var connector = Verify(view);
                    var probe = index % 5 < 2 ? host : connector;
                    switch (branch)
                    {
                        case 0: probe.Target = Key(chat, round, "member", "another"); break;
                        case 1: probe.Target = Key("switched", round, "member", account); break;
                        case 2: probe.Target = Key(chat, round, "other", account); break;
                        case 3: probe.Target = Key(chat, round + 1, "member", account); break;
                        case 4: probe.Target = new Stamp(account, chat, round, round, 2, 1, 1, true, "member"); break;
                        case 5: probe.Target = new Stamp(account, chat, round, round, 1, 2, 1, true, "member"); break;
                        case 6: probe.Authorized = false; break;
                        case 7: probe.EmptyInputBeforeFill = false; break;
                        case 8: probe.NoComposition = false; break;
                        case 9: probe.NoDialog = false; break;
                        case 10: probe.FocusVerified = false; break;
                        case 11: probe.TargetBound = false; break;
                        case 12: probe.MethodVerified = false; break;
                        case 13: probe.NoIntervention = false; break;
                        case 14: probe.ExactReadback += "!"; break;
                        case 15: engine.Interrupt(target, Intervention.Typing); break;
                        case 16: engine.Interrupt(target, Intervention.Switch); break;
                        case 17: engine.Interrupt(target, Intervention.Takeover); break;
                        case 18: engine.StopAll(Pause.Offline); engine.Resume(); break;
                        case 19: engine.StopAll(Pause.Global); engine.Resume(); break;
                        case 20: engine.Observe(Key(chat, round + 1, "member", account), clock.Live()); break;
                        case 21: engine.Present(target, Reply("编辑")); break;
                        case 22: connector = host; break;
                        case 23: probe.TailPosition++; break;
                        case 24: probe.BackgroundActivation = probe.BackgroundAllowed = true; probe.Idle = TimeSpan.FromSeconds(29); break;
                        case 25: probe.Target = new Stamp(account, chat, round, round + 1, 1, 1, 1, true, "member"); break;
                        case 26: probe.BackgroundActivation = probe.BackgroundAllowed = true; probe.Idle = TimeSpan.FromSeconds(30); break;
                    }
                    Expect(other.TryBegin(target, id, host, connector) == null, "错误账号不提交");
                    var op = engine.TryBegin(target, id, host, connector);
                    Expect((op != null) == valid, "异常轮禁止且正常轮放行：" + branch);
                    Expect(Begin(engine, view, id) == null, "不可复用点击");
                    if (!valid) { rejected++; continue; }
                    accepted++;
                    Expect(op.Target.Account == account && op.Target.Chat == chat && op.Target.Speaker == "member" &&
                        op.Target.Round == round && op.Id == id && op.Digest == view.Digest, "操作与原始预览绑定");
                    var echo = Bubble(view, id);
                    echo.Position = 41;
                    Expect(!engine.ObserveEcho(echo), "延迟同文旧气泡");
                    echo.Position = 43;
                    Expect(engine.ObserveEcho(echo) && !engine.ObserveEcho(echo), "回显只处理一次");
                    Expect(engine.Present(target, Reply()) == null, "已回显不可重新提交");
                }
            }
            return "rounds=" + rounds + " accepted=" + accepted + " rejected=" + rejected;
        }
    }
}
#endif
