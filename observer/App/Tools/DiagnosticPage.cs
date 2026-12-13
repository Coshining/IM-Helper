using System;
using System.Drawing;
using System.Windows.Forms;
using IMHelper.Diagnostics;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void RegisterDiagnostics()
        {
            Pages.Add("诊断与数据", scope => {
                if (!DiagnosticPage.Allowed(scope)) return (Control)Ui.Label("当前范围不允许查看诊断。", 480);
                return new DiagnosticPage(scope, Audit.Root, DiagnosticPage.Confirm);
            });
        }
    }

    internal sealed class DiagnosticPage : UserControl
    {
        internal readonly TextBox Details = new TextBox { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
            BackColor = Color.White, ScrollBars = ScrollBars.Vertical, AccessibleName = "诊断预览" };
        internal readonly Button Preview = Ui.Button("刷新预览");
        internal readonly Button Export = Ui.Button("确认导出…", true);
        internal readonly Label Status = Ui.Label("", 640);
        private readonly DesktopScope scope;
        private readonly string root;
        private readonly Func<IWin32Window, string, bool> confirm;
        private DiagnosticPreview snapshot;

        internal static bool Allowed(DesktopScope value)
        {
            return value != null && !value.Synthetic && !value.Stop.IsCancellationRequested &&
                value.SelectedWindow == null && value.AuthorizedWindow == IntPtr.Zero && value.Contact != "文件传输助手";
        }

        internal static bool Confirm(IWin32Window owner, string text)
        {
            return MessageBox.Show(owner, text, "仅导出预览中的诊断信息？", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        internal DiagnosticPage(DesktopScope scope, string root, Func<IWin32Window, string, bool> confirm)
        {
            this.scope = scope; this.root = root; this.confirm = confirm;
            Padding = new Padding(16);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
                FlowDirection = FlowDirection.TopDown, WrapContents = false };
            top.Controls.AddRange(new Control[] {
                Ui.Label("仅显示日志名称、大小、时间和保留状态，不读取日志正文。导出包仅保存在本机。", 640),
                Ui.Row(Preview, Export), Status });
            Controls.Add(Details); Controls.Add(top);
            Preview.Click += delegate { LoadPreview(); };
            Export.Click += delegate { Save(); };
            LoadPreview();
        }

        private void LoadPreview()
        {
            snapshot = null; Details.Clear(); Export.Enabled = false;
            if (!Allowed(scope)) { Status.Text = "授权无效，未读取诊断。"; return; }
            try
            {
                snapshot = DiagnosticService.BuildPreview(root);
                Details.Text = snapshot.ToText();
                Status.Text = "请核对下方预览，确认前不会创建压缩包。";
                Export.Enabled = true;
            }
            catch (Exception) { Status.Text = "无法生成预览，请检查本机日志目录。"; }
        }

        private void Save()
        {
            var current = snapshot;
            if (current == null || !Allowed(scope)) return;
            Export.Enabled = Preview.Enabled = false;
            try
            {
                bool approved = confirm(this, current.ToText());
                if (IsDisposed || !Allowed(scope) || current != snapshot) return;
                if (!approved) { Status.Text = "已取消，未导出。"; return; }
                var result = DiagnosticService.ExportConfirmed(root, current);
                Status.Text = "已导出到 " + result.RelativePath;
            }
            catch (Exception) { if (!IsDisposed) Status.Text = "诊断包创建失败，请检查本地目录和权限。"; }
            finally { if (!IsDisposed) Export.Enabled = Preview.Enabled = Allowed(scope); }
        }
    }
}
