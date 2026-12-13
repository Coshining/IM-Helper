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
        private sealed class VirtualProvider : IWriteDriver, IDesktopReplies, IManagedReplies, IManagedReplyConsent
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
        }

        private static void ManagedCases(string directory)
        {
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
                        input.WholeRound = text = "周六开门吗？"; input.Topic = Topic.Faq;
                        input.Evidence = mock.Answer = "周六上午十点开门。"; input.SourceId = "store-v1";
                        input.EvidenceUntilUtc = clock.UtcNow.AddMinutes(1);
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
    }
}
#endif
