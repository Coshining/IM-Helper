#if IMHELPER_APP
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Context
{
    internal sealed class PageLifetime
    {
        internal readonly SessionOwner Owner;
        internal readonly CancellationToken Stop;
        readonly CancellationTokenSource pending;
        int busy, disposed;

        internal PageLifetime(DesktopScope scope)
        {
            string plugin = scope.VerifiedPlugin;
            if (plugin != null) Owner = new SessionOwner(plugin, scope.Account, scope.Contact, scope.Group, scope.Synthetic);
            pending = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop,
                plugin == null ? CancellationToken.None : scope.PrivacyToken(plugin));
            Stop = pending.Token;
        }

        internal bool Drained { get { return Stop.IsCancellationRequested && Volatile.Read(ref busy) == 0; } }
        internal bool Ended { get { return Volatile.Read(ref disposed) != 0 && Drained; } }
        internal void Begin() { Interlocked.Increment(ref busy); }
        internal void End() { Interlocked.Decrement(ref busy); }
        internal void Cancel() { if (!Stop.IsCancellationRequested) pending.Cancel(); }
        internal void Close()
        {
            Cancel(); pending.Dispose(); Interlocked.Exchange(ref disposed, 1);
        }
    }

    internal abstract class ContextPage : FlowLayoutPanel
    {
        internal readonly PageLifetime Lifetime;
        protected readonly CancellationToken Stop;
        protected readonly Label Status = Ui.Label("", 620);

        protected ContextPage(DesktopScope scope)
        {
            Lifetime = new PageLifetime(scope);
            Stop = Lifetime.Stop;
            Disposed += delegate { Lifetime.Close(); };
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
                Lifetime.Begin();
                try { if (!Stop.IsCancellationRequested) action(); }
                catch (Exception error) { Report(error); }
                finally { Lifetime.End(); }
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
