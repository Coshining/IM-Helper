using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

internal static class QuickRead
{
    const string Fallback = "无法可靠读取，请直接粘贴来信。";

    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr window, out int pid);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);

    internal static Button Create(Form owner, Action<string> incoming, Action<string> status)
    {
        var button = new Button { Text = "读取来信", AutoSize = true };
        button.Click += async delegate {
            if (!button.Enabled || owner.IsDisposed) return;
            button.Enabled = false;
            try
            {
                IntPtr window = QuickAttach.Selected(owner);
                if (window == IntPtr.Zero)
                {
                    status("请先贴窗，选定微信独立聊天窗。");
                    return;
                }
                if (MessageBox.Show(owner, "允许本次仅在本机读取已贴微信独立窗的最后一条可见消息吗？\r\n" +
                    "不翻阅历史，不上传，不发送。核对后才填入侧栏。", "仅允许读取一次",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (QuickAttach.Selected(owner) != window) { status(Fallback); return; }

                var target = new Target(window);
                using (var stop = new CancellationTokenSource())
                {
                    EventHandler cancel = delegate { stop.Cancel(); };
                    owner.Disposed += cancel;
                    try
                    {
                        var token = stop.Token;
                        var reading = Task.Run(() => target.Read(token));
                        var finished = await Task.WhenAny(reading, Task.Delay(4000, token));
                        if (owner.IsDisposed || button.IsDisposed) return;
                        if (finished != reading) { status(Fallback); return; }
                        string text = await reading;
                        if (text == null || !target.Current(owner)) { status(Fallback); return; }
                        if (!Confirm(owner, text)) return;
                        if (!target.Current(owner)) { status(Fallback); return; }
                        incoming(text);
                    }
                    finally
                    {
                        owner.Disposed -= cancel;
                        stop.Cancel();
                    }
                }
            }
            catch (Exception) { if (!owner.IsDisposed) status(Fallback); }
            finally { if (!button.IsDisposed) button.Enabled = true; }
        };
        return button;
    }

    sealed class Target
    {
        readonly IntPtr window;
        readonly int pid, thread;
        readonly long started;

        internal Target(IntPtr selected)
        {
            window = selected;
            thread = GetWindowThreadProcessId(window, out pid);
            if (thread == 0 || pid <= 0) throw new InvalidOperationException();
            using (var process = Process.GetProcessById(pid))
            {
                if (!string.Equals(process.ProcessName, "Weixin", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException();
                started = process.StartTime.Ticks;
            }
        }

        bool Valid()
        {
            int current;
            if (GetWindowThreadProcessId(window, out current) != thread || current != pid ||
                !IsWindowVisible(window) || IsIconic(window)) return false;
            using (var process = Process.GetProcessById(pid))
                return !process.HasExited && process.StartTime.Ticks == started;
        }

        internal bool Current(Form owner)
        {
            return !owner.IsDisposed && QuickAttach.Selected(owner) == window && Valid();
        }

        bool Visible(AutomationElement element)
        {
            var info = element.Current;
            if (info.ProcessId != pid || info.IsOffscreen || !info.IsEnabled) return false;
            int handle = info.NativeWindowHandle;
            return handle == 0 || new IntPtr(handle) == window;
        }

        AutomationElement MessageList(AutomationElement root, CancellationToken stop)
        {
            var pending = new System.Collections.Generic.Queue<AutomationElement>();
            pending.Enqueue(root);
            AutomationElement found = null;
            int remaining = 256;
            while (pending.Count > 0)
            {
                stop.ThrowIfCancellationRequested();
                var children = pending.Dequeue().FindAll(TreeScope.Children, Condition.TrueCondition);
                foreach (AutomationElement child in children)
                {
                    stop.ThrowIfCancellationRequested();
                    if (--remaining < 0) return null;
                    if (!Visible(child)) continue;
                    var type = child.Current.ControlType;
                    if (type == ControlType.List)
                    {
                        if (child.Current.Name != "消息") continue;
                        if (found != null) return null;
                        found = child;
                    }
                    else if (type != ControlType.Window && type != ControlType.ListItem && type != ControlType.Edit &&
                        type != ControlType.Document && type != ControlType.Text) pending.Enqueue(child);
                }
            }
            return found;
        }

        internal string Read(CancellationToken stop)
        {
            try
            {
                if (stop.IsCancellationRequested || !Valid()) return null;
                var root = AutomationElement.FromHandle(window);
                if (!Visible(root) || new IntPtr(root.Current.NativeWindowHandle) != window ||
                    root.Current.ControlType != ControlType.Window || root.Current.ClassName != "mmui::ChatSingleWindow") return null;
                var list = MessageList(root, stop);
                if (list == null || stop.IsCancellationRequested) return null;
                var rows = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
                if (rows.Count == 0 || stop.IsCancellationRequested) return null;
                var last = rows[rows.Count - 1];
                if (!Visible(last) || last.Current.IsPassword || last.Current.ClassName != "mmui::ChatTextItemView") return null;
                var bounds = last.Current.BoundingRectangle;
                if (bounds.Width <= 0 || bounds.Height <= 0 || !list.Current.BoundingRectangle.Contains(bounds) ||
                    !root.Current.BoundingRectangle.Contains(bounds) || !Valid() || stop.IsCancellationRequested) return null;
                string text = last.Current.Name;
                if (string.IsNullOrWhiteSpace(text) || text.Length > 2000 || text.IndexOf('\0') >= 0 ||
                    stop.IsCancellationRequested || !Valid()) return null;
                return text;
            }
            catch (Exception) { return null; }
        }
    }

    static bool Confirm(Form owner, string text)
    {
        using (var preview = new Form { Text = "待核对的可见消息", ClientSize = new Size(422, 254),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false })
        {
            var cancel = new Button { Text = "取消", Left = 153, Top = 208, Width = 84, Height = 32,
                DialogResult = DialogResult.Cancel, TabIndex = 0 };
            var confirm = new Button { Text = "确认是来信并填入", Left = 247, Top = 208, Width = 158, Height = 32,
                DialogResult = DialogResult.OK, TabIndex = 1 };
            preview.Controls.AddRange(new Control[] {
                new Label { Left = 16, Top = 15, Width = 390, Height = 42,
                    Text = "无法自动判定收发方向。请对照微信核对对象和完整文字，\r\n仅在确认是对方发来的消息后填入。" },
                new TextBox { Left = 16, Top = 60, Width = 389, Height = 134, ReadOnly = true,
                    Multiline = true, ScrollBars = ScrollBars.Vertical, ShortcutsEnabled = false,
                    TabStop = false, Text = text }, cancel, confirm
            });
            preview.CancelButton = cancel;
            preview.ActiveControl = cancel;
            return preview.ShowDialog(owner) == DialogResult.OK;
        }
    }
}
