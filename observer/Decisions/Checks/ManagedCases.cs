#if DECISION_CHECKS && IMHELPER_APP
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private sealed class VirtualProvider : IWriteDriver, IDesktopReplies, IManagedReplies, IManagedReplyConsent, IManagedReplyEvidence
        {
            internal WriteContext Data;
            internal bool Permitted = true;
            internal int Calls;
            internal string Answer = "您好，很高兴见到你！";
            public WriteContext Inspect(DesktopTurn turn) { return Data; }
            public Verification Prepare(DesktopTurn turn, Guid intent, Preview preview, CancellationToken stop)
            { throw new InvalidOperationException("不允许填入"); }
            public Task<Echo> CommitAsync(DesktopTurn turn, Operation operation, CancellationToken stop)
            { throw new InvalidOperationException("不允许提交"); }
            public void Cancel(Guid intent) { }
            public Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner)
            { throw new InvalidOperationException("不允许复用手动生成"); }
            public Task<Suggestions> GenerateManagedAsync(DesktopTurn turn)
            {
                Calls++;
                return Task.FromResult(new Suggestions(Answer, "", "store-v1", "仅供参考：普通问答"));
            }
            public Task<bool> AuthorizeManagedAsync(DesktopTurn turn, IWin32Window owner) { return Task.FromResult(Permitted); }
            public bool IsManagedCurrent(DesktopTurn turn) { return Permitted; }
            public void RevokeManaged() { Permitted = false; }
            public void RevokeManaged(DesktopTurn turn) { Permitted = false; }
            public bool RecheckManaged(DesktopTurn turn, string body) { return Permitted && body == Answer; }
            internal ManagedFaq Fact;
            public ManagedFaq ResolveFaq(DesktopTurn turn, string question) { return Fact; }
        }

        private static void ManagedCases(string directory)
        {
            AlternateWindows(directory);
            OrderedEchoes(directory);
            foreach (string branch in new[] { "risk", "valid", "unsupported", "revoked", "faq" })
            using (var stop = new CancellationTokenSource())
            {
                var clock = new Clock();
                var mock = new VirtualProvider();
                var modules = new DesktopModules { Replies = mock, WriteDriver = mock };
                var router = new DecisionRouter(modules, Path.Combine(directory, "managed"), clock);
                var scope = new DesktopScope("review", branch, false, false, stop.Token);
                string status = "";
                for (int round = 1; round <= 2; round++)
                {
                    string text = round == 2 && branch == "risk" ? "帮我留位" : "你好";
                    var input = clock.Live(text);
                    if (round == 2 && branch == "faq")
                    {
                        input.WholeRound = text = "周六开门吗？"; input.Topic = Topic.None; input.Semantic = Risk.Unrated;
                        mock.Answer = "周六上午十点开门。";
                        mock.Fact = new ManagedFaq("virtual", scope.Account, scope.Contact, false, text, "store-v1", "1",
                            "问：" + text + " 答：" + mock.Answer, mock.Answer, clock.UtcNow.AddMinutes(1), false, true, true, false);
                    }
                    var turn = Sample(scope, round, text);
                    turn.Identity = new VerifiedIdentity("virtual", scope.Account, scope.Contact, false, null,
                        1, round, round, stop.Token, () => true, round);
                    Expect(modules.Publish(turn), "首次可信位置应发布");
                    mock.Data = new WriteContext { Target = Key(branch, round), IdentityVerified = true, Authorized = true,
                        W3 = true, W4 = true, Continuous = true, DetectsIntervention = true, Round = input };
                    if (branch == "unsupported") mock.Answer = "我保证退款";
                    router.Incoming(turn, () => true, message => status = message);
                    if (round == 1) router.ExecuteAsync(turn, DesktopAction.Manage, null, () => true).Wait();
                }
                if (branch == "valid")
                {
                    var original = mock.Data;
                    var duplicate = new DesktopTurn(scope, new IntPtr(2), 3, Sample(scope, 3, "你好").View, stop.Token, false);
                    duplicate.Identity = new VerifiedIdentity("virtual", scope.Account, scope.Contact, false, null,
                        1, 2, 3, stop.Token, () => true, 2);
                    mock.Data = new WriteContext { Target = new Stamp(scope.Account, branch, 2, 3, 1, 1, 1),
                        IdentityVerified = true, Authorized = true, W3 = true, W4 = true, Continuous = true,
                        DetectsIntervention = true, Round = mock.Data.Round };
                    Expect(!modules.Publish(duplicate), "同位置异窗修订不能重复发布");
                    router.Incoming(duplicate, () => true, null);
                    Expect(mock.Calls == 1, "同位置异窗修订不能重新生成");
                    mock.Data = original;
                    router.For(scope).Pulse();
                    Expect(router.BlockReason(duplicate, DesktopAction.Approve) != null && router.Managed == 1,
                        "第二窗口不得覆盖首窗操作");
                }
                Expect(mock.Calls == (branch == "risk" ? 0 : 1), "重大事项在生成前冻结");
                if (branch == "revoked") { mock.Permitted = false; router.For(scope).Pulse(); }
                if (branch == "valid" || branch == "faq")
                    Expect(status.Contains(mock.Answer) && router.Managed == 1 && router.Pending == 0, "托管终稿与依据复核");
                else Expect(router.Pending == 1 && router.Managed == 0, "撤销、重大或不可靠结果转人工");
                router.Pause();
            }
        }

        private static void OrderedEchoes(string directory)
        {
            var clock = new Clock();
            var path = Path.Combine(directory, "ordered");
            var high = Key("ordered", 111);
            var low = Key("ordered", 12);
            var incoming = clock.Live();
            incoming.SourcePlugin = "virtual";
            incoming.SourcePosition = 11;
            using (var engine = new DecisionEngine(path, high.Account, clock))
            {
                Expect(engine.Observe(high, incoming), "副窗来源位置 11");
                var old = engine.Present(high, Reply());
                Expect(engine.Confirm(old, Authority.Confirm), "确认前一位置");
                var op = Begin(engine, old, engine.Read(high.Chat).Intent);
                Expect(op.SourcePosition == 11 && engine.ObserveEcho(Bubble(old, op.Id)), "已回显位置 11");
                incoming.SourcePosition = 12;
                Expect(engine.Observe(low, incoming) && !engine.Confirm(old, Authority.Confirm), "较小本地轮次仍接受新位置");
                var preview = engine.Present(low, Reply());
                Expect(preview.Target.Round == 12 && engine.Confirm(preview, Authority.Confirm), "保留原始轮次");
                var intent = engine.Read(low.Chat).Intent;
                var wrong = Verify(preview);
                wrong.Target = new Stamp(low.Account, low.Chat, 12, 12, 1, 1, 2);
                Expect(engine.TryBegin(low, intent, Verify(preview), wrong) == null, "位置正确不覆盖授权变化");
            }
            using (var engine = new DecisionEngine(path, high.Account, clock))
            {
                Expect(!engine.Observe(high, incoming), "重启拒绝同位置高轮次");
                incoming.SourcePosition = 11;
                Expect(!engine.Observe(high, incoming), "重启拒绝旧位置");
                incoming.SourcePosition = 13; incoming.SourcePlugin = "other";
                Expect(!engine.Observe(high, incoming), "不可跨插件比较来源位置");
                incoming.SourcePlugin = "virtual";
                Expect(engine.Observe(Key("ordered", 13), incoming), "重启接收同插件新位置");
            }
        }

        private static void AlternateWindows(string directory)
        {
            var clock = new Clock();
            var provider = new VirtualProvider();
            var modules = new DesktopModules { Replies = provider, WriteDriver = provider };
            var router = new DecisionRouter(modules, Path.Combine(directory, "alternate"), clock);
            using (var stop = new CancellationTokenSource())
            {
                var scope = new DesktopScope("review", "alternate", false, false, stop.Token);
                DesktopTurn second = null;
                for (int position = 10; position <= 12; position++)
                {
                    int local = position == 11 ? 111 : position;
                    var turn = new DesktopTurn(scope, new IntPtr(position == 11 ? 2 : 1), local,
                        Sample(scope, local, "你好").View, stop.Token, position == 10);
                    turn.Identity = new VerifiedIdentity("virtual", scope.Account, scope.Contact, false, null,
                        1, local, local, stop.Token, () => true, position);
                    provider.Data = new WriteContext { Target = Key(scope.Contact, local), IdentityVerified = true,
                        Authorized = true, W3 = true, W4 = true, Continuous = true, DetectsIntervention = true,
                        Round = clock.Live() };
                    Expect(modules.Publish(turn), "交替窗口首次发布");
                    router.Incoming(turn, () => modules.OwnsPosition(turn), null);
                    if (position == 10) router.ExecuteAsync(turn, DesktopAction.Manage, null, () => true).Wait();
                    if (position == 11) second = turn;
                    Expect(provider.Calls == position - 10, "alternate.second 可信位置 " + position);
                    Expect(router.BlockReason(turn, DesktopAction.Confirm) == null, "最新窗口拥有轮次");
                }
                Expect(router.BlockReason(second, DesktopAction.Approve) != null, "副窗旧批准必须失效");
                router.ExecuteAsync(second, DesktopAction.TakeOver, null, () => true).Wait();
                Expect(router.Managed == 1 && provider.Calls == 2, "副窗旧操作不能接管最新一轮");
                router.Pause();
            }
        }
    }
}
#endif
