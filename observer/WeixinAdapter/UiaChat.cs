#if IMHELPER_APP
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using IMHelper.Decisions;

namespace IMHelper.WeixinDevice
{
    internal static class Elements
    {
        internal static AutomationElement Unique(AutomationElement parent, ControlType type, string name, string id = null)
        {
            if (parent == null) return null;
            var condition = new PropertyCondition(AutomationElement.ControlTypeProperty, type);
            var items = parent.FindAll(TreeScope.Descendants, condition).Cast<AutomationElement>().Where(element =>
                (id == null || element.Current.AutomationId == id) && (name == null || element.Current.Name == name) &&
                element.Current.ProcessId == parent.Current.ProcessId && !element.Current.IsOffscreen).Take(2).ToArray();
            return items.Length == 1 ? items[0] : null;
        }

        internal static string Key(AutomationElement element)
        {
            return element == null ? null : String.Join(".", element.GetRuntimeId());
        }

        internal static T Pattern<T>(AutomationElement element, AutomationPattern pattern) where T : class
        {
            object value;
            return element != null && element.Current.IsEnabled && element.TryGetCurrentPattern(pattern, out value)
                ? value as T : null;
        }
    }

    internal sealed class Editor
    {
        private readonly AutomationElement input;
        private readonly ValuePattern edit;
        private readonly AutomationElement button;
        internal readonly string Id;

        internal Editor(AutomationElement root, string automationId = "chat_input_field")
        {
            input = Elements.Unique(root, ControlType.Edit, null, automationId);
            button = Elements.Unique(root, ControlType.Button, "发送");
            if (input == null || button == null || input.Current.IsPassword) return;
            edit = Elements.Pattern<ValuePattern>(input, ValuePattern.Pattern);
            Id = Elements.Key(input) + "/" + Elements.Key(button);
        }

        internal string Value
        {
            get { return edit != null && !edit.Current.IsReadOnly ? edit.Current.Value : null; }
        }

        internal bool Fill(string text, Func<bool> allowed)
        {
            if (Value != String.Empty || !allowed() || Value != String.Empty) return false;
            edit.SetValue(text);
            return true;
        }

        internal bool Invoke(string text, Func<bool> allowed)
        {
            var send = Elements.Pattern<InvokePattern>(button, InvokePattern.Pattern);
            if (send == null || !allowed() || Value != text || String.IsNullOrWhiteSpace(text)) return false;
            send.Invoke();
            return true;
        }

        [DllImport("imm32")] private static extern IntPtr ImmGetContext(IntPtr window);
        [DllImport("imm32")] private static extern bool ImmReleaseContext(IntPtr window, IntPtr context);
        [DllImport("imm32", CharSet = CharSet.Unicode)]
        private static extern int ImmGetCompositionString(IntPtr context, uint index, IntPtr buffer, int size);

        internal bool NoComposition()
        {
            if (input == null || !input.Current.HasKeyboardFocus) return false;
            var window = new IntPtr(input.Current.NativeWindowHandle);
            if (window == IntPtr.Zero) return false;
            var context = ImmGetContext(window);
            if (context == IntPtr.Zero) return false;
            try { return ImmGetCompositionString(context, 8, IntPtr.Zero, 0) == 0; }
            finally { ImmReleaseContext(window, context); }
        }
    }

    internal sealed class UiaChat : IChatDevice
    {
        private readonly Target target;
        private readonly Func<bool> authorized;
        private readonly Func<AutomationElement, AutomationElement, Reading> decode;
        private readonly Func<AutomationElement, Message> bubble;
        private readonly Func<AutomationElement, EchoKind> delivery;
        private readonly Func<bool> uninterrupted;

        internal UiaChat(Target target, Func<bool> authorized, Func<bool> uninterrupted,
            Func<AutomationElement, AutomationElement, Reading> decode,
            Func<AutomationElement, Message> bubble, Func<AutomationElement, EchoKind> delivery)
        {
            this.target = target; this.authorized = authorized; this.decode = decode;
            this.bubble = bubble; this.delivery = delivery; this.uninterrupted = uninterrupted;
        }

        [DllImport("user32")] private static extern IntPtr GetLastActivePopup(IntPtr window);

        private bool Available()
        {
            return target != null && target.Handle != IntPtr.Zero && target.ThreadId > 0 &&
                target.Handle == Desktop.GetForegroundWindow() && WindowLifetime.SameProcess(target) &&
                GetLastActivePopup(target.Handle) == target.Handle && !Desktop.Bounds(target.Handle).IsEmpty &&
                target.Handle == Desktop.GetForegroundWindow() && authorized() && target.Handle == Desktop.GetForegroundWindow();
        }

        private AutomationElement Root()
        {
            if (!Available()) return null;
            var root = AutomationElement.FromHandle(target.Handle);
            if (root.Current.ProcessId != target.Pid || !root.Current.IsEnabled || root.Current.IsOffscreen ||
                root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty,
                    ControlType.Window)) != null) return null;
            return root;
        }

        public Reading Read()
        {
            try
            {
                var root = Root();
                var list = Elements.Unique(root, ControlType.List, "消息");
                if (list == null || decode == null) return null;
                var reading = decode(root, list);
                if (reading == null || !Available()) return null;
                reading.InputId = new Editor(root).Id;
                reading.Window = target.Handle;
                reading.ProcessStart = target.ProcessStart;
                reading.WriteAllowed &= reading.InputId != null && bubble != null && delivery != null && uninterrupted != null;
                return reading;
            }
            catch (Exception) { return null; }
        }

        private Editor Locate(Reading before)
        {
            if (!before.WriteAllowed || !before.Same(Read()) || !uninterrupted()) return null;
            var editor = new Editor(Root());
            return editor.Id != null && editor.Id == before.InputId && editor.NoComposition() ? editor : null;
        }

        public string Input(Reading before)
        {
            var editor = Locate(before);
            return editor == null ? null : editor.Value;
        }

        public bool Fill(Reading before, string text, Func<bool> allowed)
        {
            var editor = Locate(before);
            return editor != null && editor.Fill(text, () => allowed() && Available() && editor.NoComposition() && uninterrupted());
        }

        public bool Invoke(Reading before, string text, Func<bool> allowed)
        {
            var editor = Locate(before);
            return editor != null && editor.Invoke(text, () => allowed() && Available() && editor.NoComposition() && uninterrupted());
        }

        public Echo Observe(Reading before)
        {
            var root = Root();
            var list = Elements.Unique(root, ControlType.List, "消息");
            if (list == null || !uninterrupted() || !before.Same(Read())) return new Echo();
            var rows = list.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>()
                .Where(row => !row.Current.IsOffscreen).Reverse().Take(2).ToArray();
            if (rows.Length != 2 || rows.Any(row => row.Current.ClassName != "mmui::ChatTextItemView")) return null;
            var last = bubble(rows[0]);
            var prior = bubble(rows[1]);
            if (last == null || last.Position <= before.Tail) return null;
            if (prior == null || !before.Rows.Last().Same(prior) || last.Sender != before.Target.Account ||
                !Available() || !uninterrupted()) return new Echo();
            var status = delivery(rows[0]);
            if (status == EchoKind.Inconclusive) return null;
            return new Echo { Target = before.Target, Kind = status, Body = last.Body,
                Position = last.Position, FromSelf = true };
        }
    }
}
#endif
