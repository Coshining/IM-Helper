#if IMHELPER_APP
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Replies;

namespace IMHelper.App
{
    internal sealed partial class DesktopReplies : IManagedReplies, IManagedReplyConsent
    {
        private readonly Func<IWin32Window, ReplyPreview, CancellationToken, string, Task<bool>> askManaged = ReplyConsent.AskAsync;
        private readonly TimeSpan duration = TimeSpan.FromMinutes(30);

        internal DesktopReplies(Action<DesktopTurn, ReplyContext> enrich, Func<string, CloudReplyService> create,
            Func<IWin32Window, ReplyPreview, CancellationToken, string, Task<bool>> ask, TimeSpan duration)
            : this(enrich, create, ReplyConsent.AskAsync)
        {
            if (duration <= TimeSpan.Zero || duration > TimeSpan.FromMinutes(30)) throw new ArgumentOutOfRangeException("duration");
            this.duration = duration;
            askManaged = ask;
        }

        private static ReplyContext Minimal(string message)
        {
            return new ReplyContext { Messages = new[] { new ReplyMessage(true, message) } };
        }

        private string Evidence(DesktopTurn turn)
        {
            return turn.Scope.Group || Knowledge != null ? null : ManagedGrant.Fingerprint(Context(turn, null));
        }

        public async Task<bool> AuthorizeManagedAsync(DesktopTurn turn, IWin32Window owner)
        {
            if (owner == null) return false;
            try
            {
                if (!ManagedGrant.Verified(turn)) return false;
                var identity = turn.Identity;
                using (var activity = Track(turn))
                using (var pending = CancellationTokenSource.CreateLinkedTokenSource(activity.Stop))
                {
                    pending.Token.ThrowIfCancellationRequested();
                    if (!BeginConsent(activity)) return false;
                    try
                    {
                        var service = create(identity.Account);
                        var example = Minimal("周六开门吗？");
                        example.Evidence = new[] { new ReplyEvidence("演示门店", "v1", "营业时间", "周六上午十点开门。") };
                        var plan = service.Preview(example);
                        if (plan.Status != ReplyStatus.Ready) return false;
                        string evidence = Evidence(turn);
                        string notice = (identity.Group ? "群聊（仅真实直接提及，回复全群可见）：" : "私聊：") +
                            identity.Plugin + " / " + identity.Account + " → " + identity.Contact +
                            "\n仅向下列服务商提供单条问候、致谢或普通问答及获准的依据。群内仅用本群公开资料。下方为虚构样例。" +
                            "\n30 分钟内至多 10 次，每分钟至多 2 次。示例总预留 " + ReplyConsent.Yuan(10 * plan.EstimatedYuan) +
                            "，每次另核预算。仅授权生成，不授予发送权。";
                        if (pending.IsCancellationRequested || !turn.Verified ||
                            !await askManaged(owner, plan, pending.Token, notice)) return false;
                        if (pending.IsCancellationRequested || turn.Identity != identity || !ManagedGrant.Verified(turn) ||
                            !service.ConfigurationCurrent(plan.Revision) || Evidence(turn) != evidence || pending.IsCancellationRequested)
                            return false;
                        lock (activities)
                        {
                            ReplyActivity current;
                            if (!authorizing.TryGetValue(activity.Owner.Key, out current) || current != activity ||
                                pending.IsCancellationRequested || Access(activity.Owner).IsCancellationRequested) return false;
                            grants.Add(activity.Owner.Key, new ManagedGrant(turn, plan.Revision, evidence, service, duration));
                            return true;
                        }
                    }
                    finally
                    {
                        lock (activities)
                        {
                            ReplyActivity current;
                            if (authorizing.TryGetValue(activity.Owner.Key, out current) && current == activity)
                                authorizing.Remove(activity.Owner.Key);
                        }
                    }
                }
            }
            catch (Exception) { return false; }
        }

        public bool IsManagedCurrent(DesktopTurn turn)
        {
            var active = FindGrant(turn);
            if (active == null || turn == null || turn.Scope != active.Scope) return false;
            try
            {
                if (active.Matches(turn) && !Access(active.Owner).IsCancellationRequested && active.Service.ConfigurationCurrent(active.Configuration) &&
                    Evidence(turn) == active.Evidence && active == FindGrant(turn) && !active.Stop.IsCancellationRequested) return true;
            }
            catch (Exception) { }
            Drop(active);
            return false;
        }

        public async Task<Suggestions> GenerateManagedAsync(DesktopTurn turn)
        {
            var elapsed = Stopwatch.StartNew();
            if (turn == null || turn.Scope == null || turn.Baseline || turn.Stop.IsCancellationRequested ||
                turn.Scope.Stop.IsCancellationRequested || turn.View == null || turn.View.Rows == null || turn.View.Rows.Length == 0)
                return ReplyDisplay.Empty("基线或已失效轮次不能托管生成。");
            var rows = turn.View.Rows;
            if (rows.Last() == null || rows.Last().Own) return ReplyDisplay.Empty("没有待回复的来信。");
            if (turn.Scope.Synthetic) return DemoConversation.Suggest(turn, null);
            var active = FindGrant(turn);
            if (active == null || !IsManagedCurrent(turn)) return ReplyDisplay.Empty("托管联网授权缺失、失效或依据已变化。");
            ManagedInput input;
            try { input = Inspect(turn); }
            catch (Exception) { input = null; }
            if (input == null) return ReplyDisplay.Empty("缺少整轮核验、直接提及或有效依据，请本人处理。");
            if (!active.Start(turn)) return ReplyDisplay.Empty("重复、旧轮次、并发或已达到托管额度。");
            try
            {
                using (var activity = Track(turn))
                using (var pending = CancellationTokenSource.CreateLinkedTokenSource(active.Stop, activity.Stop))
                {
                    var remaining = TimeSpan.FromSeconds(15) - elapsed.Elapsed;
                    if (remaining <= TimeSpan.Zero) return ReplyDisplay.Empty(ReplyDisplay.Reason(ReplyStatus.Timeout));
                    pending.CancelAfter(remaining);
                    var stop = pending.Token;
                    var plan = active.Service.Preview(input.Request());
                    if (plan.Status != ReplyStatus.Ready) return ReplyDisplay.Empty(ReplyDisplay.Reason(plan.Status));
                    var fresh = Inspect(turn);
                    if (fresh == null || input.Stamp(null) != fresh.Stamp(null) || plan.Revision != active.Configuration ||
                        !active.SameRound(turn) || stop.IsCancellationRequested)
                        return ReplyDisplay.Empty("托管授权或配置已失效。");
                    var result = await active.Service.GenerateAsync(plan, plan.Data,
                        () => !stop.IsCancellationRequested && elapsed.ElapsedMilliseconds < 15000, stop);
                    if (stop.IsCancellationRequested || active != FindGrant(turn) || !active.SameRound(turn) || !IsManagedCurrent(turn) ||
                        elapsed.ElapsedMilliseconds >= 15000) return ReplyDisplay.Empty("托管超时、撤销或依据已变化。");
                    if (result.Status != ReplyStatus.Success) return ReplyDisplay.Show(result);
                    if (result.Decision != ReplyDecision.Review || result.Risk != "无" || !result.ChargeYuan.HasValue)
                        return ReplyDisplay.Empty("存在风险、需本人判断或费用待核，已停止托管生成。");
                    if (!input.Supports(result)) return ReplyDisplay.Empty("模型候选无法与本轮授权证据绑定，请本人处理。");
                    var shown = ReplyDisplay.Show(result);
                    active.Receipt = input.Stamp(shown.First);
                    if (!RecheckManaged(turn, shown.First) || stop.IsCancellationRequested || elapsed.ElapsedMilliseconds >= 15000)
                    {
                        active.Receipt = null;
                        return ReplyDisplay.Empty("来源、权限或轮次变化，请本人处理。");
                    }
                    return shown;
                }
            }
            catch (Exception) { return ReplyDisplay.Empty("托管生成失败，请本人核查。"); }
            finally { active.Busy = false; }
        }
    }
}
#endif
