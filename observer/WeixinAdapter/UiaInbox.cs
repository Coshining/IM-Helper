#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace IMHelper.WeixinDevice
{
    internal sealed class UiaInbox : IInboxDevice
    {
        private readonly string account;
        private readonly Func<AutomationElement, string> identify;
        private readonly Func<AutomationElement, Unread> decode;
        private readonly Func<AutomationElement, Unread, bool> selected;
        private readonly IWindowSource windows;
        private readonly bool visual;

        internal UiaInbox(string account, IWindowSource windows, bool visual,
            Func<AutomationElement, string> identify = null, Func<AutomationElement, Unread> decode = null,
            Func<AutomationElement, Unread, bool> selected = null)
        {
            this.account = account; this.windows = windows; this.visual = visual;
            this.identify = identify; this.decode = decode; this.selected = selected;
        }

        private Target MainWindow()
        {
            var targets = windows.Discover().Where(item => item.Kind == Kind.Main).ToArray();
            return targets.Length == 1 && Visible(targets[0]) ? targets[0] : null;
        }

        private static bool Visible(Target target)
        {
            return target != null && Desktop.Clear(target, Desktop.Bounds(target.Handle));
        }

        private static AutomationElement[] Cells(AutomationElement list)
        {
            return list.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>()
                .Where(row => !row.Current.IsOffscreen && row.Current.ProcessId == list.Current.ProcessId).ToArray();
        }

        internal static int? Hint(string name)
        {
            int count;
            var match = Regex.Match(name ?? "", @"^[^\r\n]+\r?\n\[(\d{1,6})条\]");
            return match.Success && Int32.TryParse(match.Groups[1].Value, out count) && count > 0 ? count : (int?)null;
        }

        private InboxPage Unverified(Target target, AutomationElement list, Func<bool> valid)
        {
            var rows = new List<Unread>();
            int position = 0;
            if (list != null) foreach (var row in Cells(list))
            {
                if (!valid()) break;
                position++;
                if (row.Current.ClassName != "mmui::ChatSessionCell") continue;
                var count = Hint(row.Current.Name);
                if (count.HasValue) rows.Add(new Unread { Chat = "可见行 " + position, Count = count, HintOnly = true });
            }
            if (rows.Count == 0 && visual && valid())
            {
                var hits = Badges.Preview(target);
                foreach (int ordinal in Enumerable.Range(1, hits))
                    rows.Add(new Unread { Chat = "红点候选 " + ordinal, HintOnly = true });
            }
            return new InboxPage { Account = account, Rows = rows.ToArray(),
                Gap = "只显示本机可见候选；账号、对象、折叠分组未核验，不翻页、不打开" };
        }

        public IEnumerable<InboxPage> Pages(bool scroll, Func<bool> valid)
        {
            if (!valid()) yield break;
            var target = MainWindow();
            if (!Visible(target) || !valid()) yield break;
            var root = AutomationElement.FromHandle(target.Handle);
            var list = Elements.Unique(root, ControlType.List, "会话");
            if (identify == null || decode == null)
            {
                var hints = Unverified(target, list, valid);
                if (valid() && Visible(target)) yield return hints;
                yield break;
            }
            if (list == null || identify(root) != account) { yield return null; yield break; }
            var pattern = Elements.Pattern<ScrollPattern>(list, ScrollPattern.Pattern);
            Func<bool> safe = () => valid() && Visible(target) && identify(root) == account;
            Func<bool> canMove = () => scroll && safe() && Desktop.GetForegroundWindow() == target.Handle;
            if (pattern != null && pattern.Current.VerticallyScrollable && pattern.Current.VerticalScrollPercent > 0 && canMove())
            {
                pattern.SetScrollPercent(ScrollPattern.NoScroll, 0);
                Thread.Sleep(100);
            }
            double previous = -1;
            while (safe())
            {
                bool movable = pattern != null && pattern.Current.VerticallyScrollable;
                double percent = movable ? pattern.Current.VerticalScrollPercent : 0;
                if (percent <= previous) yield break;
                var cells = Cells(list);
                var rows = cells.Select(cell => cell.Current.ClassName == "mmui::ChatSessionCell" ? decode(cell) : null).ToArray();
                if (!safe()) yield break;
                bool last = pattern != null && (!movable || percent >= 100);
                string gap = rows.Any(row => row == null) ? "存在折叠分组或未知会话" :
                    previous < 0 && percent > 0 ? "未从顶部开始" : null;
                yield return new InboxPage { Account = account, Rows = rows, Last = last, Gap = gap };
                if (last || !movable || !canMove()) yield break;
                previous = percent;
                pattern.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
                Thread.Sleep(100);
            }
        }

        public bool Open(string requested, Unread item, Func<bool> valid)
        {
            if (requested != account || identify == null || decode == null || selected == null || !valid()) return false;
            var target = MainWindow();
            if (target == null || !valid()) return false;
            var root = AutomationElement.FromHandle(target.Handle);
            Func<bool> safe = () => valid() && Visible(target) && Desktop.GetForegroundWindow() == target.Handle &&
                identify(root) == account;
            if (!safe()) return false;
            var list = Elements.Unique(root, ControlType.List, "会话");
            if (list == null) return false;
            var cells = Cells(list).Where(cell => cell.Current.ClassName == "mmui::ChatSessionCell" &&
                item.Matches(decode(cell))).ToArray();
            if (cells.Length != 1) return false;
            var invoke = Elements.Pattern<InvokePattern>(cells[0], InvokePattern.Pattern);
            if (invoke == null || !safe() || !item.Matches(decode(cells[0])) || !valid()) return false;
            invoke.Invoke();
            for (int attempt = 0; attempt < 10 && safe(); attempt++)
            {
                if (selected(root, item)) return true;
                Thread.Sleep(100);
            }
            return false;
        }
    }
}
#endif
