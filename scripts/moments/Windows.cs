using System;
using System.Threading;
using System.Linq;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.Moments;

static partial class Checks
{
    sealed class Fake : IFeedWindow
    {
        internal int Steps;
        internal Action Reading = delegate { };
        public void Prepare(bool allowActions, Action check) { check(); Steps++; }
        public Entry[] Read()
        {
            Steps++; Reading();
            return new[] { Cell.Parse(Start, "林 新店试营业 包含2张图片 刚刚", "林", "a") };
        }
        public bool Next() { Steps++; return false; }
        public void Release() { Steps++; }
    }

    static void Windows()
    {
        var row = Cell.Parse(Start, "林\n新店试营业 包含2张图片 刚刚", "林", "a");
        Check(row.Body == "新店试营业" && row.Media == "包含2张图片", "控件解析");
        Check(Cell.Parse(Start, "林 视频 昨天", "林", "").Body == "", "视频占位");
        var book = Seed();
        book.Rules.Idle = true;
        uint tick = unchecked((uint)Environment.TickCount);
        var gate = new DesktopGate(() => tick);
        using (var cancel = new CancellationTokenSource())
        {
            int probes = 0;
            Func<string> inspect = () => { probes++; return "合成控件"; };
            Compatibility.Check(false, false, cancel.Token, inspect);
            Compatibility.Check(true, true, cancel.Token, inspect);
            Compatibility.Check(true, false, new CancellationToken(true), inspect);
            Check(probes == 0, "未授权、演练、暂停不诊断");
            Check(Compatibility.Check(true, false, cancel.Token, inspect) == "合成控件" && probes == 1, "一次授权一次结构检查");
            Check(!Compatibility.Check(true, false, cancel.Token, () => { throw new Exception("合成敏感信息"); }).Contains("敏感"), "不显示内部错误正文");
            using (var panel = new MomentsPanel("合成甲", "合成乙", false, true, cancel.Token, gate))
            {
                var tabs = panel.Controls.OfType<TabControl>().Single();
                Check(tabs.TabCount == 3 && tabs.SelectedTab.Text == "授权与设置", "管理页默认关闭");
                Check(tabs.TabPages[0].Text == "动态中心" && tabs.TabPages[1].Text == "跟进日报", "管理页入口");
                panel.ReplayEdits(book, Start, Check);
            }
            var fake = new Fake();
            var poll = new Poll(gate, cancel.Token, book, Start);
            poll.Run(fake);
            Check(fake.Steps == 0 && poll.Failure.Contains("30"), "未空闲");
            tick = unchecked(tick - 40000);
            fake.Reading = () => tick++;
            poll = new Poll(gate, cancel.Token, book, Start);
            poll.Run(fake);
            Check(fake.Steps == 2 && poll.Failure.Contains("让出"), "人工接手不翻页不关闭");
            fake = new Fake { Reading = () => gate.TryEnter(DesktopPriority.Confirm, cancel.Token) };
            poll = new Poll(gate, cancel.Token, book, Start);
            poll.Run(fake);
            Check(fake.Steps == 2 && poll.Failure.Contains("让出"), "确认发送抢占");
            fake = new Fake { Reading = cancel.Cancel };
            poll = new Poll(gate, cancel.Token, book, Start);
            poll.Run(fake);
            Check(fake.Steps == 2 && poll.Failure.Contains("让出"), "暂停打断");
        }
    }
}

namespace IMHelper.Moments
{
    internal sealed partial class MomentsPanel
    {
        internal void ReplayEdits(Book sample, DateTime now, Action<bool, string> check)
        {
            book = sample;
            book.Rules.Analyze = true;
            var round = new Round(book, now);
            round.Page(new[] { new Entry(now, "林", "新店试营业", "刚刚"), new Entry(now, "林", "旧动态", "2分钟前") });
            round.Apply(book);
            RefreshViews();
            check(!comment.ReadOnly && comment.Text.Contains("祝"), "命中可编辑");
            verified.Checked = true;
            CreateDraft();
            check(!draft.ReadOnly && !verified.Checked, "一次性核实");
            comment.Text = "编辑评论"; draft.Text = "本次草稿";
            RefreshViews(true);
            check(comment.Text == "编辑评论" && draft.Text == "本次草稿", "定时刷新保留编辑");
            book.Posts.Clear();
            RefreshViews(true);
            check(comment.Text == "" && draft.Text == "" && current == null, "删除同步清空");
            using (var session = new CancellationTokenSource())
            using (var token = new CancellationTokenSource())
            {
                var scope = new DesktopScope(account, contact, false, false, session.Token);
                var turn = new DesktopTurn(scope, IntPtr.Zero, 1, new Snapshot(contact, new Bubble(false, "合成")), session.Token, false);
                turn.Identity = new VerifiedIdentity("weixin", account, contact, false, "", 1, 1, 1, token.Token, () => true);
                var entry = new Entry(DateTime.Now, "林", "新店", "刚刚");
                var post = new Post(new Mark(entry, "", DateTime.Now), entry, "测试") { Verified = true };
                book.Posts.Add(post);
                RefreshViews();
                Attach(scope, new WeakReference<DesktopTurn>(turn));
                verified.Checked = true;
                check(suggestion != null, "合成轮次关联");
                draft.Text = "模拟已生成"; draft.ReadOnly = false;
                token.Cancel();
                check(suggestion == null && !verified.Checked && draft.ReadOnly && draft.Text == "" && !draft.CanUndo, "轮次失效同步清除");
                GC.KeepAlive(turn);
            }
        }
    }
}
