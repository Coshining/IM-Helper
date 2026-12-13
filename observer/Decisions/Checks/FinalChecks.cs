#if DECISION_CHECKS && IMHELPER_APP
using System;
using System.IO;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Decisions.Checks
{
    public static partial class Suite
    {
        private static void FinalChecks(string directory)
        {
            foreach (string branch in new[] { "privacy", "typing", "priority", "grant", "disposed" })
            using (var stop = new CancellationTokenSource())
            using (var privacy = new CancellationTokenSource())
            {
                var clock = new Clock();
                var scope = new DesktopScope("review", "guard", false, false, stop.Token);
                scope.Protect(plugin => privacy.Token);
                var turn = Sample(scope, 2, "你好");
                turn.Identity = new VerifiedIdentity("virtual", scope.Account, scope.Contact, false, null,
                    1, 2, 2, stop.Token, () => true, 2);
                uint sample = 1;
                var gate = new DesktopGate(() => sample);
                bool allowed = true;
                var view = new Preview(Key("guard", 2), "你好", new Assessment(Risk.Routine, "问候"), clock.UtcNow.AddMinutes(1));
                var state = new Snapshot { Preview = view, Status = Stage.Confirmed };
                using (var lease = gate.TryEnter(DesktopPriority.Managed, stop.Token))
                using (var guard = new WriteGuard(turn, state, lease, stop.Token, clock, () => allowed))
                {
                    Expect(guard.Check(), "最终校验初始有效");
                    if (branch == "privacy") privacy.Cancel();
                    if (branch == "typing") sample++;
                    if (branch == "priority") Expect(gate.TryEnter(DesktopPriority.Confirm, stop.Token) == null, "等待原租约退出");
                    if (branch == "grant") allowed = false;
                    if (branch == "disposed") guard.Dispose();
                    Expect(!guard.Check(), "设备临界点拒绝：" + branch);
                    allowed = true; sample = 1;
                    Expect(!guard.Check(), "撤销后不复活");
                }
            }
            foreach (string branch in new[] { "public", "private", "other", "quoted", "ambiguous", "answered", "unresolved" })
            using (var stop = new CancellationTokenSource())
            {
                var clock = new Clock();
                var mock = new VirtualProvider();
                var modules = new DesktopModules { Replies = mock, WriteDriver = mock };
                var router = new DecisionRouter(modules, Path.Combine(directory, "groups"), clock);
                var scope = new DesktopScope("review", branch, true, false, stop.Token);
                var question = "周六开门吗？";
                var turn = Sample(scope, 2, "@本人 " + question);
                turn.Identity = new VerifiedIdentity("virtual", scope.Account, branch, true, "member", 1, 2, 2,
                    stop.Token, () => true, 2);
                Expect(scope.BindPlugin(turn.Identity) && modules.Publish(turn), "群身份与锚点");
                var round = clock.Live(turn.View.Rows[0].Text);
                round.Topic = Topic.None; round.Semantic = Risk.Unrated;
                round.Mention = branch == "other" ? Mention.Other : Mention.DirectVerified;
                if (branch == "quoted") round.Quotes = "原价打七折";
                if (branch == "unresolved") round.Unresolved = "原价打七折";
                if (branch == "answered") round.AlreadyAnswered = true;
                if (branch == "ambiguous") round.Gaps = Gap.MultipleSpeakers;
                round.PublicGroupSourcesOnly = branch != "private";
                mock.Data = new WriteContext { Target = Key(branch, 2, "member"), Round = round, W3 = true, W4 = true,
                    W7 = true, Continuous = true, Authorized = true, IdentityVerified = true, DetectsIntervention = true,
                    VerifiedQuestion = question };
                mock.Fact = new ManagedFaq("virtual", scope.Account, branch, true, question, "v1", "1", "周六开门。",
                    "周六开门。", clock.UtcNow.AddHours(1), true, true, true, false);
                router.Incoming(turn, () => true, null);
                var proof = router.For(scope).Prove(turn);
                Expect((proof != null) == (branch == "public"), "群内整轮复核：" + branch);
                if (proof != null) Expect(proof.Identity == turn.Identity && proof.Question == question &&
                    proof.DirectMention && proof.PublicOnly, "直接提及原始身份");
                if (branch == "unresolved" || branch == "quoted") Expect(router.Pending == 1, "群议价转人工");
                router.Pause();
            }
        }
    }
}
#endif
