#if IMHELPER_APP
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Context
{
    internal abstract class ContextPage : FlowLayoutPanel
    {
        readonly CancellationTokenSource pending;
        protected readonly CancellationToken Stop;
        protected readonly Label Status = Ui.Label("", 620);

        protected ContextPage(DesktopScope scope)
        {
            pending = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop);
            Stop = pending.Token;
            Disposed += delegate { pending.Cancel(); pending.Dispose(); };
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            AutoScroll = true;
            Padding = new Padding(12);
            Row(Ui.Label(scope.Account + "  /  " + (scope.Group ? "群聊：" : "会话：") + scope.Contact, 610));
            Row(Status);
        }

        protected void Row(params Control[] controls) { Controls.Add(Ui.Row(controls)); }
        protected static Label Label(string text) { return Ui.Label(text, 610); }
        protected static TextBox Field(string title, int width = 170, string value = "")
        {
            return new TextBox { AccessibleName = title, Width = width, Text = value, MaxLength = 512 };
        }

        protected static TextBox Area(string title, int height, bool edit = false)
        {
            return new TextBox { AccessibleName = title, Width = 610, Height = height, Multiline = true,
                ScrollBars = ScrollBars.Vertical, ReadOnly = !edit, ShortcutsEnabled = edit, BackColor = Color.White };
        }

        protected Button Command(string title, Action action, bool primary = false)
        {
            var button = Ui.Button(title, primary);
            button.Click += delegate {
                if (Stop.IsCancellationRequested) return;
                try { action(); }
                catch (Exception error) { Report(error); }
            };
            return button;
        }

        protected void Report(Exception error)
        {
            if (Stop.IsCancellationRequested) return;
            Status.Text = error is ContextError ? error.Message : "操作失败，请检查文本格式、权限或系统组件。";
            ScrollControlIntoView(Status.Parent);
        }

        protected bool Confirm(string text)
        {
            return !Stop.IsCancellationRequested && MessageBox.Show(this, text, "核对授权范围", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes && !Stop.IsCancellationRequested;
        }

        protected string Choose(string filter)
        {
            using (var dialog = new OpenFileDialog { Filter = filter, RestoreDirectory = true, DereferenceLinks = false })
                return dialog.ShowDialog(this) == DialogResult.OK && !Stop.IsCancellationRequested ? dialog.FileName : null;
        }
    }
}
#endif
