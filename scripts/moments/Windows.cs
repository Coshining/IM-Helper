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
            using (var panel = new MomentsPanel("合成甲", "合成乙", false, true, cancel.Token, gate))
            {
                var tabs = panel.Controls.OfType<TabControl>().Single();
                Check(tabs.TabCount == 3 && tabs.SelectedTab.Text == "授权与设置", "管理页默认关闭");
                Check(tabs.TabPages[0].Text == "动态中心" && tabs.TabPages[1].Text == "跟进日报", "管理页入口");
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
