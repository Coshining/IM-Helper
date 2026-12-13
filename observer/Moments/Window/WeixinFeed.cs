using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace IMHelper.Moments
{
    internal sealed class WeixinFeed : IFeedWindow
    {
        readonly Rules rules;
        readonly string account;
        internal string VerifiedAccount { get; private set; }
        Target main, feed;
        Action check;
        bool owned;
        AutomationElement root, timeline;
        ScrollPattern scroll;

        internal WeixinFeed(Rules rules, string account) { this.rules = rules; this.account = account; }

        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);

        void Interactive()
        {
            check();
            var input = OpenInputDesktop(0, false, 0x100);
            if (input == IntPtr.Zero) throw new Waiting("桌面不可交互");
            CloseDesktop(input);
        }

        static AutomationElement One(AutomationElement parent, AutomationProperty property, string value, ControlType type = null)
        {
            Condition match = new PropertyCondition(property, value);
            if (type != null) match = new AndCondition(match, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
            var nodes = parent.FindAll(TreeScope.Descendants, match);
            if (nodes.Count != 1 || nodes[0].Current.IsOffscreen || !nodes[0].Current.IsEnabled ||
                nodes[0].Current.ProcessId != parent.Current.ProcessId || nodes[0].Current.BoundingRectangle.IsEmpty)
                throw new Waiting("未找到唯一可见的目标控件");
            return nodes[0];
        }

        static AutomationElement Button(AutomationElement parent, string name)
        {
            return One(parent, AutomationElement.NameProperty, name, ControlType.Button);
        }

        void VerifyAccount()
        {
            Interactive();
            int pid;
            Desktop.GetWindowThreadProcessId(main.Handle, out pid);
            if (pid != main.Pid || !WindowLifetime.SameProcess(main) || Desktop.Bounds(main.Handle).IsEmpty)
                throw new Waiting("等待可见的微信主窗");
            var app = AutomationElement.FromHandle(main.Handle);
            string identity = One(app, AutomationElement.AutomationIdProperty, rules.AccountControl).Current.Name;
            if (app.Current.ClassName != "mmui::MainWindow" || identity != account)
                throw new Waiting("当前账号未核验");
            VerifiedAccount = identity;
        }

        Target Locate()
        {
            var windows = new List<Target>();
            Desktop.EnumWindows(delegate(IntPtr handle, IntPtr ignored) {
                int pid;
                int thread = Desktop.GetWindowThreadProcessId(handle, out pid);
                if (pid == main.Pid && Desktop.Caption(handle) == "朋友圈")
                    windows.Add(new Target(handle, pid, Kind.Unknown, "朋友圈", main.ProcessStart, thread));
                return true;
            }, IntPtr.Zero);
            if (windows.Count > 1) throw new Waiting("存在多个朋友圈窗口");
            return windows.SingleOrDefault();
        }

        bool Visible()
        {
            var area = Desktop.Bounds(feed.Handle);
            if (!WindowLifetime.SameProcess(feed) || area.IsEmpty || !System.Windows.Forms.Screen.FromRectangle(area).Bounds.Contains(area))
                return false;
            bool found = false;
            Desktop.EnumWindows(delegate(IntPtr handle, IntPtr ignored) {
                if (handle == feed.Handle) { found = true; return false; }
                return !area.IntersectsWith(Desktop.Bounds(handle));
            }, IntPtr.Zero);
            return found;
        }

        void Guard()
        {
            VerifyAccount();
            if (feed == null || !Visible() ||
                root.Current.ClassName != "mmui::SNSWindow" || root.Current.FrameworkId != "Qt" ||
                root.Current.ProcessId != main.Pid || root.Current.Name != "朋友圈" || !root.Current.IsEnabled)
                throw new Waiting("朋友圈被遮挡、最小化或身份变化");
            check();
        }

        void Settle(int milliseconds)
        {
            for (int elapsed = 0; elapsed < milliseconds; elapsed += 50) { check(); Thread.Sleep(50); }
            Interactive();
        }

        void Bind()
        {
            root = AutomationElement.FromHandle(feed.Handle);
            Guard();
            timeline = One(root, AutomationElement.AutomationIdProperty, "sns_list", ControlType.List);
            Button(root, "刷新");
            object pattern;
            if (!timeline.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern)) throw new Waiting("无法验证列表顶部");
            scroll = (ScrollPattern)pattern;
            if (scroll.Current.VerticallyScrollable && scroll.Current.VerticalScrollPercent != 0)
                throw new Waiting("等待朋友圈回到顶部，保留浏览位置");
        }

        public void Prepare(bool allowActions, Action validate)
        {
            check = validate;
            Interactive();
            if (rules.AccountControl == "" || rules.AuthorControl == "") throw new Waiting("缺少账号或作者控件标识");
            var windows = new global::Weixin().Discover().Where(item => item.Kind == Kind.Main).ToArray();
            if (windows.Length != 1) throw new Waiting("等待唯一的微信 4.2.1.11 主窗");
            main = windows[0];
            VerifyAccount();
            feed = Locate();
            if (feed == null)
            {
                if (!allowActions) throw new Waiting("等待已打开的朋友圈，未授权自动打开");
                var button = Button(AutomationElement.FromHandle(main.Handle), "朋友圈");
                var open = (InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern);
                VerifyAccount();
                if (!Desktop.Clear(main, Desktop.Bounds(main.Handle)) || Locate() != null) throw new Waiting("主窗遮挡或窗口变化");
                check();
                open.Invoke();
                Settle(1500);
                feed = Locate();
                if (feed == null) throw new Waiting("未观察到新窗口");
                owned = true;
            }
            Bind();
            if (allowActions && !owned)
            {
                var refresh = (InvokePattern)Button(root, "刷新").GetCurrentPattern(InvokePattern.Pattern);
                Guard();
                refresh.Invoke();
                Settle(1500);
                Bind();
            }
        }

        public Entry[] Read()
        {
            Guard();
            DateTime now = DateTime.Now;
            var frame = timeline.Current.BoundingRectangle;
            var entries = new List<Entry>();
            var items = timeline.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            foreach (AutomationElement item in items)
            {
                check();
                var bounds = item.Current.BoundingRectangle;
                if (item.Current.IsOffscreen || !frame.IntersectsWith(bounds)) continue;
                if (item.Current.ClassName != "mmui::TimeLineContentCell") continue;
                if (!frame.Contains(bounds))
                {
                    if (bounds.Top < frame.Top || entries.Count == 0) throw new Waiting("动态只显示了一部分");
                    break;
                }
                string id = item.Current.AutomationId;
                if (rules.StablePrefix == "" || !id.StartsWith(rules.StablePrefix, StringComparison.Ordinal) || id == rules.StablePrefix) id = "";
                string author = One(item, AutomationElement.AutomationIdProperty, rules.AuthorControl).Current.Name;
                entries.Add(Cell.Parse(now, item.Current.Name, author, id));
            }
            Guard();
            return entries.ToArray();
        }

        public bool Next()
        {
            if (!owned || !scroll.Current.VerticallyScrollable || scroll.Current.VerticalScrollPercent >= 100) return false;
            Guard();
            scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.SmallIncrement);
            Settle(400);
            return true;
        }

        public void Release()
        {
            if (!owned) return;
            var close = (WindowPattern)root.GetCurrentPattern(WindowPattern.Pattern);
            Guard();
            close.Close();
        }
    }
}
