#if IMHELPER_APP
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed partial class DesktopAdapter
    {
        private bool Live(DesktopTurn turn)
        {
            if (!Accessible || turn != current || active == null || active.IsCancellationRequested || !recheck()) return false;
            WriteContext check = Inspect(turn);
            return Validate(turn, check) == null && check != null && context.Target.Matches(check.Target);
        }

        internal bool Resolve(Pending item, Choice choice)
        {
            if (!Accessible || item == null || item.Target.Chat != scope.Contact ||
                !engine.Resolve(item, choice)) return false;
            RefreshCounts();
            return true;
        }

        public async Task<string> ExecuteAsync(DesktopTurn turn, DesktopAction action, string body, Func<bool> verify)
        {
            try
            {
                string problem = BlockReason(turn, action);
                if (problem != null) return problem;
                if (action == DesktopAction.TakeOver)
                {
                    Invalidate(turn);
                    return "已接管，不再托管。已经执行的操作不能撤回。";
                }
                if (turn != current || verify == null || !verify() || !Live(turn)) return "对象已变化，请重新核对";
                recheck = verify;
                var target = context.Target;
                if (action == DesktopAction.Manage)
                {
                    if (!scope.Synthetic)
                    {
                        var consent = modules.Replies as IManagedReplyConsent;
                        if (consent == null || !(modules.Replies is IManagedReplyEvidence) || !(modules.Replies is IManagedReplies) ||
                            !await consent.AuthorizeManagedAsync(turn, Form.ActiveForm) || !Live(turn) ||
                            !consent.IsManagedCurrent(turn))
                        {
                            RevokeGrant(turn);
                            return "未获托管生成授权，保留本人处理";
                        }
                    }
                    var now = clock.UtcNow;
                    var grant = new Grant { Allowed = Topic.Greeting | Topic.Thanks | Topic.Faq, ExplicitSelection = true,
                        GroupVisibilityAccepted = !target.Group || scope.Synthetic,
                        CanDetectIntervention = context.DetectsIntervention, ContinuousObservation = context.Continuous,
                        WindowStartUtc = now, WindowEndUtc = now.AddMinutes(30) };
                    if (target.Group && !scope.Synthetic)
                    {
                        grant.GroupVisibilityAccepted = MessageBox.Show("仅响应真实直接提及的问候、致谢和群内公开问答。回复对全群可见，托管 30 分钟。",
                            "托管 " + target.Chat, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                    }
                    if (!Live(turn) || !engine.Enable(target, grant))
                    {
                        RevokeGrant(turn);
                        return "不能开启，请核对授权、待办及现有托管";
                    }
                    RefreshCounts();
                    return "已托管 30 分钟，仅限新问候、致谢和已核实问答，发出前 5 秒可接管";
                }
                if (action == DesktopAction.Defer || action == DesktopAction.Reject)
                {
                    Pending item = Items().FirstOrDefault(entry => entry.Target.Matches(target));
                    bool deferred = action == DesktopAction.Defer;
                    return Resolve(item, deferred ? Choice.Defer : Choice.RejectAndTakeOver)
                        ? (deferred ? "保留待办，未批准" : "已拒绝并接管") : "暂无匹配的待办";
                }
                if (String.IsNullOrWhiteSpace(body)) return "请先预览完整正文";
                var view = engine.Present(target, new Draft { Body = body, Complete = true,
                    Semantic = Risk.Clarify, PublicGroupSourcesOnly = !target.Group || scope.Synthetic });
                RefreshCounts();
                if (view == null) return engine.Read(target.Chat).Reason ?? "本轮不可提交";
                var authority = action == DesktopAction.Approve ? Authority.PersonalApproval : Authority.Confirm;
                if (!engine.Confirm(view, authority)) return "请核对待办、对象和终稿，重大事项须单独批准";
                return await Submit(turn, false);
            }
            catch (Exception) { Pause(); return "决策异常，已暂停，请核查实际结果。"; }
        }

        private void Notify(Notice notice)
        {
            if (!Accessible) return;
            if (shared != null && !Items().Any(item => item.Id == notice.Item) &&
                !engine.History(scope.Contact).Any(operation => operation.Id == notice.Item)) return;
            if (publish != null) publish(notice.Text);
            if (scope.Synthetic || !Application.MessageLoop) return;
            if (notification == null) notification = new NotifyIcon { Text = "IM-Helper", Visible = true,
                Icon = System.Drawing.SystemIcons.Information };
            notification.ShowBalloonTip(5000, "IM-Helper", notice.Text, ToolTipIcon.Info);
        }

        internal async void Pulse()
        {
            try
            {
                if (scope == null || scope.Stop.IsCancellationRequested) { Pause(); return; }
                if (!Accessible)
                {
                    var clear = Cleared;
                    if (clear != null) clear();
                    if (notification != null) { notification.Dispose(); notification = null; }
                    return;
                }
                engine.Tick(); RefreshCounts();
                if (current == null || submitting) return;
                DesktopTurn turn = current;
                if (!Live(turn)) { Invalidate(turn); return; }
                var state = engine.Read(scope.Contact);
                if (state == null || state.Status != Stage.Countdown || !state.Target.Matches(context.Target)) return;
                if (!scope.Synthetic && !Authorized(turn, context, state.Preview.Body))
                {
                    HandOff(turn, "托管授权或原始依据失效");
                    return;
                }
                if (state.DueUtc > clock.UtcNow)
                {
                    if (publish != null) publish(String.Format("{0} 秒后回复 {1}：{2}（接管可取消）",
                        Math.Ceiling((state.DueUtc - clock.UtcNow).TotalSeconds), scope.Contact, state.Preview.Body));
                    return;
                }
                string message = await Submit(turn, true);
                if (turn == current && publish != null) publish(message);
            }
            catch (Exception) { Pause(); }
        }

        private static Verification DemoCheck(Preview view, long tail)
        {
            return new Verification { Target = view.Target, ExactReadback = view.Body, TailPosition = tail,
                IdentityKnown = true, Authorized = true, TargetBound = true, LatestRound = true,
                EmptyInputBeforeFill = true, NoComposition = true, NoDialog = true, FocusVerified = true,
                MethodVerified = true, NoIntervention = true, DesktopExclusive = true, SpeakerVerified = true,
                PublicSourcesVerified = true, StillUnanswered = true };
        }

        private async Task<string> Submit(DesktopTurn turn, bool managed)
        {
            if (submitting || !Live(turn)) return "已中止，请重新核验";
            var state = engine.Read(scope.Contact);
            if (state.Intent == Guid.Empty || !state.Target.Matches(context.Target)) return "旧操作已失效";
            var driver = scope.Synthetic ? null : modules.WriteDriver as IGuardedWriteDriver;
            if (!scope.Synthetic && driver == null) { Invalidate(turn); return "驱动未支持最终复验，已中止"; }
            CancellationToken stop = active.Token;
            submitting = true;
            try
            {
                if (scope.Synthetic)
                {
                    var demo = engine.TryBegin(state.Target, state.Intent, DemoCheck(state.Preview, turn.View.Rows.Length),
                        DemoCheck(state.Preview, turn.View.Rows.Length));
                    if (demo == null) return "演练已中止";
                    var bubble = new Echo { Target = demo.Target, Operation = demo.Id, Body = state.Preview.Body,
                        Position = demo.TailPosition + 1, FromSelf = true, Kind = EchoKind.NewSelfBubble };
                    return engine.ObserveEcho(bubble) ? "演练已回显，未真实发送" : "演练结果未知";
                }
                var priority = managed ? DesktopPriority.Managed : DesktopPriority.Confirm;
                using (var lease = modules.Gate.TryEnter(priority, stop, managed))
                {
                    if (lease == null || !lease.Valid || !Live(turn)) return "等待安全桌面";
                    var guard = new WriteGuard(turn, state, lease, stop, clock, () =>
                        current == turn && !revoked && recheck != null && recheck() && modules.OwnsPosition(turn) &&
                        modules.WriteDriver == driver && (!managed || FinalEvidence(turn, state.Preview.Body)));
                    using (guard)
                    using (var binding = driver.BindGuard(turn, state.Intent, guard.Check))
                    {
                    if (binding == null || !guard.Check()) { Invalidate(turn); return "写入许可已撤销"; }
                    if (managed && !Authorized(turn, context, state.Preview.Body)) { HandOff(turn, "授权已撤销"); return "授权已撤销"; }
                    var checkedState = engine.Read(state.Target.Chat);
                    if (checkedState == null || checkedState.Intent != state.Intent || !lease.Valid ||
                        stop.IsCancellationRequested || clock.UtcNow < checkedState.DueUtc ||
                        checkedState.Status != (managed ? Stage.Countdown : Stage.Confirmed)) return "意图已失效";
                    var connector = driver.Prepare(turn, state.Intent, state.Preview, stop);
                    var fresh = Inspect(turn);
                    if (!guard.Check() || !Live(turn) || Validate(turn, fresh) != null || fresh.HostCheck == null ||
                        connector == null || driver != modules.WriteDriver)
                    {
                        Invalidate(turn);
                        return "前置核验失败，已接管";
                    }
                    var operation = engine.TryBegin(state.Target, state.Intent, fresh.HostCheck, connector);
                    if (operation == null) { Invalidate(turn); return "复验未通过，禁止提交"; }
                    if (!guard.Check() || !Live(turn) || (managed && !Authorized(turn, context, state.Preview.Body))) return "目标变化，需本人核查，禁止重试";
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
                    {
                        var limit = Task.Delay(TimeSpan.FromSeconds(10), timeout.Token);
                        var pending = driver.CommitAsync(turn, operation, timeout.Token);
                        if (await Task.WhenAny(pending, limit) != pending)
                        {
                            timeout.Cancel();
                            return "结果未知，请核查，禁止重试";
                        }
                        timeout.Cancel();
                        Echo echo = await pending;
                        if (stop.IsCancellationRequested || turn != current || echo == null || !engine.ObserveEcho(echo))
                            return "未核实回显，禁止重试";
                        return echo.Kind == EchoKind.FailureMarker ? "明确失败，请核查" : "界面已回显，不代表送达";
                    }
                    }
                }
            }
            finally
            {
                submitting = false;
                if (driver != null) driver.Cancel(state.Intent);
                if (engine != null) RefreshCounts();
            }
        }
    }
}
#endif
