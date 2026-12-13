using System.Windows.Forms;

namespace Quick
{
    internal sealed partial class Sidebar
    {
        private void EditNotes()
        {
            var target = current;
            using (var dialog = Dialog(target.Name + " · 资料", 392))
            {
                var title = new Label { Text = "联系人背景、手动粘贴的历史、常用知识", AutoSize = true,
                    Left = 14, Top = 14, ForeColor = Ink };
                var notes = new TextBox { Left = 14, Top = 44, Width = 322, Height = 242,
                    Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical,
                    AccessibleName = "联系人资料", Text = target.Notes, MaxLength = 12000 };
                var policy = new Label { Text = "仅存于本次会话，退出即清除。", ForeColor = Muted,
                    Left = 14, Top = 298, AutoSize = true };
                var cancel = new Button { Text = "取消", Left = 146, Top = 342, Width = 84,
                    Height = 32, DialogResult = DialogResult.Cancel };
                var save = new Button { Text = "保存资料", Left = 238, Top = 342, Width = 98,
                    Height = 32, DialogResult = DialogResult.OK };
                Style(cancel, false);
                Style(save, true);
                dialog.CancelButton = cancel;
                dialog.Controls.AddRange(new Control[] { title, notes, policy, cancel, save });
                if (dialog.ShowDialog(this) != DialogResult.OK || current != target || target.Notes == notes.Text) return;
                target.Notes = notes.Text;
                revision++;
                Notify(target.Notes.Length == 0 ? "已清空当前联系人资料。" : "已更新当前联系人资料，仅本次有效。");
            }
        }
    }
}
