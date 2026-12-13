#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Replies;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void RegisterReplies()
        {
            var adapter = new DesktopReplies(Enrich, account => new CloudReplyService(DesktopReplies.OpenStore(account)),
                ReplyConsent.AskAsync);
            Replies = adapter;
            adapter.RoundProof = turn => ManagedRound == null ? null : ManagedRound(turn);
            adapter.Knowledge = (turn, question) => ManagedKnowledge == null ? null : ManagedKnowledge(turn, question);
            ContextInvalidated += adapter.InvalidateManaged;
            Pages.Add("模型与费用", scope => {
                if (scope.Synthetic || scope.Stop.IsCancellationRequested) return Ui.Label("当前模式不访问云端配置。", 480);
                return new ReplySettingsPage(scope, DesktopReplies.OpenStore(scope.Account), InvalidateContext);
            });
        }
    }

    internal sealed partial class DesktopReplies : IDesktopReplies
    {
        private readonly Action<DesktopTurn, ReplyContext> enrich;
        private readonly Func<string, CloudReplyService> create;
        private readonly Func<IWin32Window, ReplyPreview, CancellationToken, Task<bool>> confirm;
        private readonly HashSet<Guid> generating = new HashSet<Guid>();

        internal DesktopReplies(Action<DesktopTurn, ReplyContext> enrich, Func<string, CloudReplyService> create,
            Func<IWin32Window, ReplyPreview, CancellationToken, Task<bool>> confirm)
        {
            this.enrich = enrich;
            this.create = create;
            this.confirm = confirm;
        }

        internal static ReplyStore OpenStore(string account)
        {
            return new ReplyStore(ReplyDirectory(), account);
        }

        internal static string ReplyDirectory()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(root)) throw new IOException();
            return Path.Combine(root, "IM-Helper", "Replies");
        }

        private ReplyContext Context(DesktopTurn turn, string tone)
        {
            var rows = turn.View.Rows;
            var messages = rows.Skip(Math.Max(0, rows.Length - 12)).Select(row => new ReplyMessage(!row.Own, row.Text)).ToArray();
            var context = new ReplyContext { Messages = messages };
            enrich(turn, context);
            var terms = new[] { turn.Scope.Account, turn.Scope.Contact, turn.Identity.Speaker, turn.View.Title };
            context.PrivateTerms = terms.Concat(context.PrivateTerms ?? new string[0])
                .Where(term => !string.IsNullOrWhiteSpace(term)).Distinct().ToArray();
            context.Style = string.Join("\n", new[] { context.Style, tone }.Where(text => !string.IsNullOrWhiteSpace(text)));
            if (context.Style.Length == 0) context.Style = null;
            return context;
        }

        public async Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner)
        {
            if (turn == null || turn.Scope == null || turn.Stop.IsCancellationRequested || turn.Scope.Stop.IsCancellationRequested)
                return ReplyDisplay.Empty("已暂停或轮次已结束。");
            if (turn.Scope.Synthetic) return DemoConversation.Suggest(turn, tone);
            if (!generating.Add(turn.Id)) return ReplyDisplay.Empty("本轮正在生成，请勿重复提交。");
            try
            {
                if (!turn.Verified || string.IsNullOrWhiteSpace(turn.Scope.Account) || string.IsNullOrWhiteSpace(turn.Scope.Contact))
                    return ReplyDisplay.Empty("账号或联系人未核验，当前内容仅供本机预览。");
                var identity = turn.Identity;
                if (identity.Group && string.IsNullOrWhiteSpace(identity.Speaker))
                    return ReplyDisplay.Empty("群内发言人未核验，不允许联网。");
                if (turn.View == null || turn.View.Rows == null || turn.View.Rows.Length == 0 || turn.View.Rows.Last().Own)
                    return ReplyDisplay.Empty("当前没有待回复的来信。");
                var control = owner as Control;
                if (owner == null || (control != null && (control.IsDisposed || control.Disposing)))
                    return ReplyDisplay.Empty("侧栏已关闭。");
                using (var pending = Track(turn))
                {
                    EventHandler closed = delegate { pending.Cancel(); };
                    if (control != null) control.Disposed += closed;
                    try
                    {
                        var stop = pending.Stop;
                        stop.ThrowIfCancellationRequested();
                        var service = create(identity.Account);
                        var context = Context(turn, tone);
                        var plan = service.Preview(context);
                        if (plan.Status != ReplyStatus.Ready) return ReplyDisplay.Empty(ReplyDisplay.Reason(plan.Status));
                        Func<bool> current = () => !stop.IsCancellationRequested && !plan.Revoked.IsCancellationRequested &&
                            turn.Identity == identity && turn.Verified;
                        if (!current()) return ReplyDisplay.Empty(ReplyDisplay.Reason(ReplyStatus.Stale));
                        bool allowed = await confirm(owner, plan, stop);
                        if (!current()) return ReplyDisplay.Empty(ReplyDisplay.Reason(ReplyStatus.Stale));
                        if (!allowed) return ReplyDisplay.Empty(ReplyDisplay.Reason(ReplyStatus.Denied));
                        var result = await service.GenerateAsync(plan, plan.Data, () => !stop.IsCancellationRequested, stop);
                        return ReplyDisplay.Show(current() ? result : result.Suppress(ReplyStatus.Stale));
                    }
                    finally { if (control != null) control.Disposed -= closed; }
                }
            }
            catch (OperationCanceledException) { return ReplyDisplay.Empty(ReplyDisplay.Reason(ReplyStatus.Cancelled)); }
            catch (Exception) { return ReplyDisplay.Empty("核验或生成失败，请检查本机配置和各模块资料授权。"); }
            finally { generating.Remove(turn.Id); }
        }
    }
}
#endif
