#if IMHELPER_APP
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;

namespace IMHelper.WeixinDevice
{
    internal sealed class VisibleMessages
    {
        private readonly Func<bool> valid;
        internal string Status { get; private set; }

        internal VisibleMessages(Func<bool> valid) { this.valid = valid; }

        internal static bool? Side(Rect list, Rect bubble)
        {
            if (list.IsEmpty || bubble.IsEmpty || list.Width < 200 || bubble.Width < 1 || bubble.Height < 1 ||
                !list.Contains(bubble)) return null;
            double left = (bubble.Left - list.Left) / list.Width;
            double right = (list.Right - bubble.Right) / list.Width;
            if (left < .25 && right > .5) return false;
            if (right < .25 && left > .5) return true;
            return null;
        }

        private Snapshot Missing(string reason) { Status = reason; return null; }

        internal Snapshot Read(Target target)
        {
            if (!valid() || target.Kind != Kind.Chat || target.IsAssistant) return Missing("窗口授权已失效");
            var root = AutomationElement.FromHandle(target.Handle);
            if (!valid() || root.Current.ProcessId != target.Pid || root.Current.NativeWindowHandle != target.Handle.ToInt32() ||
                root.Current.ClassName != "mmui::ChatSingleWindow" || !valid()) return Missing("独立窗角色无法核实");
            var filters = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List),
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
            var lists = root.FindAll(TreeScope.Descendants, filters).Cast<AutomationElement>()
                .Where(item => valid() && item.Current.ProcessId == target.Pid && item.Current.Name == "消息").Take(2).ToArray();
            if (lists.Length != 1 || !valid()) return Missing("缺少唯一可见的 UIA 消息列表，不自动改用截图");
            var list = lists[0];
            var bounds = list.Current.BoundingRectangle;
            var visible = new PropertyCondition(AutomationElement.IsOffscreenProperty, false);
            if (!valid()) return Missing("配对已失效");
            var rows = list.FindAll(TreeScope.Children, visible);
            if (rows.Count == 0 || !valid()) return Missing("未识别到可见消息行");
            var last = rows[rows.Count - 1];
            if (last.Current.ProcessId != target.Pid || last.Current.ClassName != "mmui::ChatTextItemView" ||
                !bounds.Contains(last.Current.BoundingRectangle) || !valid()) return Missing("末行不是完整可见的文本气泡");
            var texts = last.FindAll(TreeScope.Children, new AndCondition(visible,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)));
            if (texts.Count != 1 || !valid() || texts[0].Current.ProcessId != target.Pid)
                return Missing("缺少唯一可见的文本节点");
            var body = texts[0];
            var box = body.Current.BoundingRectangle;
            bool? own = Side(bounds, box);
            if (!own.HasValue || !last.Current.BoundingRectangle.Contains(box) || !valid())
                return Missing("无法区分左右气泡，未取正文");
            string text = body.Current.Name;
            if (!valid() || body.Current.IsOffscreen || box != body.Current.BoundingRectangle ||
                String.IsNullOrWhiteSpace(text) || text.Length > 4096) return Missing("文本为空、过长或已变化");
            Status = "本机临时预览 · 左右方向仅供参考，账号及联系人未核验";
            return new Snapshot(target.Caption, new Bubble(own.Value, text));
        }
    }
}
#endif
