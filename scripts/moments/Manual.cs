using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.Moments;
using IMHelper.Replies;

static partial class Checks
{
    sealed class FakeReplies : IDesktopReplies
    {
        internal readonly TaskCompletionSource<Suggestions> Result = new TaskCompletionSource<Suggestions>();
        internal Action<DesktopTurn, ReplyContext> Supply;
        internal DesktopTurn Turn;
        internal readonly ReplyContext Context = new ReplyContext();
        internal IDesktopReplies Create(Action<DesktopTurn, ReplyContext> supply) { Supply = supply; return this; }
        public Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner)
        {
            Turn = turn; Supply(turn, Context); return Result.Task;
        }
    }

    static void Manual()
    {
        using (var scopeStop = new CancellationTokenSource())
        using (var revoked = new CancellationTokenSource())
        {
            var scope = new DesktopScope("合成账号", "合成对象", false, false, scopeStop.Token);
            var turn = new DesktopTurn(scope, IntPtr.Zero, 1, new Snapshot("模拟", new Bubble(false, "你好")), scope.Stop, false);
            var seen = new WeakReference<DesktopTurn>(turn);
            var book = new Book(); book.Rules.Enabled = true;
            var now = DateTime.Now;
            var entry = new Entry(now, "林", "新店试营业", "刚刚");
            var post = new Post(new Mark(entry, "", now), entry, "内部筛选原因") { Verified = true };
            book.Posts.Add(post);
            Func<PrivateSuggestion> confirm = () => PrivateSuggestion.Confirm(scope, seen, book, post, true);
            Check(confirm() == null, "拒绝未核验身份");
            foreach (string invalid in new[] { "账号", "对象", "群", "插件", "失效", "正常" })
            {
                turn.Identity = new VerifiedIdentity(invalid == "插件" ? "other" : "weixin",
                    invalid == "账号" ? "另一个账号" : scope.Account, invalid == "对象" ? "另一个对象" : scope.Contact,
                    invalid == "群", "", 1, 1, 1, revoked.Token, () => invalid != "失效");
                if (invalid != "正常") Check(confirm() == null, "拒绝" + invalid);
            }
            Check(PrivateSuggestion.Confirm(scope, seen, book, post, false) == null, "未确认作者");
            post.First = now.AddDays(-7);
            Check(confirm() == null, "过期不可用");
            post.First = now;
            var response = new Suggestions("合成回复", "", "", "");
            using (var grant = confirm())
            {
                var fake = new FakeReplies();
                var task = grant.Generate(null, fake.Create);
                Check(fake.Turn != turn && fake.Turn.Identity == turn.Identity && fake.Turn.View == turn.View, "隔离请求");
                Check(fake.Context.Evidence.Single().Quote.EndsWith(post.Body) && !fake.Context.Evidence.Single().Quote.Contains(post.Reason)
                    && fake.Context.Messages == null && fake.Context.Profile == null && fake.Context.PrivateTerms.Single() == post.Author, "仅选中正文");
                var other = new ReplyContext();
                try { fake.Supply(turn, other); throw new Exception("共享上下文泄露"); } catch (OperationCanceledException) { }
                Check(other.Evidence == null && grant.Generate(null, fake.Create).Result == null, "一次性且不共享");
                fake.Result.SetResult(response);
                Check(task.Result == response, "本人确认本次生成");
            }
            foreach (string invalid in new[] { "换人", "撤销", "清除", "过期", "换轮" })
            {
                var grant = confirm();
                var fake = new FakeReplies();
                var task = grant.Generate(null, fake.Create);
                if (invalid == "换人") seen.SetTarget(null);
                if (invalid == "撤销") grant.Dispose();
                if (invalid == "清除") book.Posts.Clear();
                if (invalid == "过期") post.First = now.AddDays(-7);
                if (invalid == "换轮") revoked.Cancel();
                if (invalid == "撤销" || invalid == "换轮") Check(fake.Turn.Stop.IsCancellationRequested, "在途取消");
                fake.Result.SetResult(response);
                Check(task.Result == null, invalid + "拒绝迟到结果");
                if (invalid != "撤销") grant.Dispose();
                seen.SetTarget(turn); post.First = now;
                if (book.Posts.Count == 0) book.Posts.Add(post);
            }
            using (var privacy = new CancellationTokenSource())
            {
                scope.Protect(plugin => plugin == "weixin" ? privacy.Token : new CancellationToken(true));
                turn.Identity = new VerifiedIdentity("weixin", scope.Account, scope.Contact, false, "", 1, 2, 2,
                    scope.Stop, () => true);
                using (var grant = confirm())
                {
                    var fake = new FakeReplies();
                    var pending = grant.Generate(null, fake.Create);
                    privacy.Cancel();
                    Check(fake.Turn.Stop.IsCancellationRequested && confirm() == null, "隐私令牌中止且禁止重绑");
                    fake.Result.SetResult(response);
                    Check(pending.Result == null, "拒绝清理后的回写");
                }
            }
        }
    }
}
