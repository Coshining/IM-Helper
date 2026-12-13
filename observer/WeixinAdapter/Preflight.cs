#if IMHELPER_APP
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows.Automation;
using IMHelper.App;
using IMHelper.Decisions;

namespace IMHelper.WeixinDevice
{
    internal sealed class Profile
    {
        internal Func<AutomationElement, string> Account { get; set; }
        internal Func<AutomationElement, string> Contact { get; set; }
        internal Func<AutomationElement, AutomationElement, Reading> Round { get; set; }
        internal Func<AutomationElement, Message> Direction { get; set; }
        internal Func<AutomationElement, EchoKind> Delivery { get; set; }
        internal Func<bool> NoIntervention { get; set; }
        internal Func<AutomationElement, Unread> Unread { get; set; }
        internal Func<AutomationElement, Unread, bool> Selected { get; set; }
        internal bool InboxReady { get { return Account != null && Unread != null && Selected != null; } }

        internal bool Identity(DesktopScope scope, AutomationElement root)
        {
            return !scope.Synthetic && scope.Stop.CanBeCanceled && !scope.Stop.IsCancellationRequested &&
                root != null && Account != null && Contact != null && Account(root) == scope.Account &&
                Contact(root) == scope.Contact;
        }
    }

    internal sealed class Preflight
    {
        private readonly Profile profile;
        internal Preflight(Profile profile) { this.profile = profile; }

        private static Target Foreground(DesktopScope scope)
        {
            if (scope.Synthetic || scope.Stop.IsCancellationRequested || scope.Group || scope.Contact != "文件传输助手")
                return null;
            var window = Desktop.GetForegroundWindow();
            int pid;
            int thread = Desktop.GetWindowThreadProcessId(window, out pid);
            if (window == IntPtr.Zero || thread == 0) return null;
            using (var process = Process.GetProcessById(pid))
            {
                if (process.ProcessName != "Weixin" || process.MainModule.FileVersionInfo.FileVersion != "4.2.1.11" ||
                    !Desktop.Caption(window, true).StartsWith("Qt", StringComparison.Ordinal)) return null;
                var root = AutomationElement.FromHandle(window);
                if (root.Current.ProcessId != pid || root.Current.ClassName != "mmui::ChatSingleWindow" ||
                    Desktop.Caption(window) != scope.Contact) return null;
                var target = new Target(window, pid, Kind.Chat, scope.Contact, process.StartTime.ToUniversalTime().Ticks, thread);
                return Desktop.GetForegroundWindow() == window && Desktop.Clear(target, Desktop.Bounds(window)) ? target : null;
            }
        }

        internal IChatDevice Connect(DesktopScope scope)
        {
            if (profile.Account == null || profile.Contact == null || profile.Round == null) return null;
            try
            {
                var target = Foreground(scope);
                if (target == null) return null;
                return new UiaChat(target, () => !scope.Stop.IsCancellationRequested &&
                    profile.Identity(scope, AutomationElement.FromHandle(target.Handle)), profile.NoIntervention,
                    profile.Round, profile.Direction, profile.Delivery);
            }
            catch (Exception) { return null; }
        }

        internal string Check(DesktopScope scope, Func<bool> valid)
        {
            try
            {
                if (scope.Synthetic || !valid()) return "未授权或桌面忙，未检查。";
                var target = Foreground(scope);
                if (target == null || !valid()) return "拒绝：当前不是可核验的 4.2.1.11 文件传输助手独立窗。未搜索或切换。";
                var root = AutomationElement.FromHandle(target.Handle);
                return Inspect(scope, root, () => valid() && Desktop.GetForegroundWindow() == target.Handle &&
                    Desktop.Clear(target, Desktop.Bounds(target.Handle)));
            }
            catch (Exception) { return "拒绝：当前窗口控件不可用或证据中断。"; }
        }

        internal string Inspect(DesktopScope scope, AutomationElement root, Func<bool> valid)
        {
            if (!valid() || scope.Synthetic || scope.Stop.IsCancellationRequested || scope.Group ||
                scope.Contact != "文件传输助手" || root == null) return "拒绝：授权、范围或窗口已变化。";
            if (!profile.Identity(scope, root))
            {
                var input = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "chat_input_field"));
                var listType = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List);
                int inputs = root.FindAll(TreeScope.Descendants, input).Count;
                if (!valid()) return "拒绝：前台窗口或授权已变化。";
                int lists = root.FindAll(TreeScope.Descendants, listType).Count;
                if (!valid()) return "拒绝：前台窗口或授权已变化。";
                return "拒绝：缺少已校准的账号及联系人唯一标识，或标识不符。已知输入控件 " + inputs +
                    " 个，列表控件 " + lists + " 个（不代表可用）。未读取草稿、气泡或消息正文。";
            }
            var editor = new Editor(root);
            if (!valid() || editor.Id == null || editor.Value != String.Empty) return "拒绝：输入框或发送按钮不唯一、已有草稿或无法回读。";
            if (!editor.NoComposition() || profile.NoIntervention == null || !profile.NoIntervention())
                return "拒绝：不能排除输入法组词、焦点变化或人工介入。";
            var list = Elements.Unique(root, ControlType.List, "消息");
            if (list == null || profile.Round == null || profile.Direction == null || profile.Delivery == null)
                return "拒绝：缺少最新一轮、本人方向或发送失败标识。";
            var frame = profile.Round(root, list);
            var tail = list.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().LastOrDefault();
            var message = tail == null ? null : profile.Direction(tail);
            if (frame == null || message == null || !frame.Valid(scope) || !frame.Rows.Last().Same(message) ||
                !frame.Unanswered || !frame.Continuous || !frame.WriteAllowed || !frame.AutoAllowed ||
                !valid() || !profile.Identity(scope, root)) return "拒绝：缺少当前会话、末尾原消息锚点或写入许可。";
            return "仅控件预检通过。仍须逐条审批、独立回读、操作号落盘和新增本人回显；本次未输入或提交。";
        }
    }
}
#endif
