using System;
using System.Drawing;
using System.Windows.Forms;

namespace Quick
{
    internal sealed partial class Sidebar
    {
        private void Notify(string text)
        {
            if (!IsDisposed && status != null) status.Text = text;
        }

        private void Receive(string text)
        {
            if (IsDisposed || incoming == null || String.IsNullOrWhiteSpace(text)) return;
            if (text.Length > incoming.MaxLength) { Notify("来信过长，请分段粘贴。"); return; }
            if (incoming.Text == text) Regenerate();
            else incoming.Text = text;
        }

        private void PasteMessage()
        {
            try
            {
                string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (String.IsNullOrWhiteSpace(text)) Notify("剪贴板里没有文字。");
                else Receive(text);
            }
            catch (Exception) { Notify("无法粘贴，请稍后再试。"); }
        }

        private void CopyReply(int slot)
        {
            string body = replies[slot].Text;
            if (String.IsNullOrWhiteSpace(body)) return;
            try { Clipboard.SetText(body, TextDataFormat.UnicodeText); }
            catch (Exception) { Notify("复制失败，请稍后再试。"); return; }
            current.Remember(body);
            revision++;
            UpdateHistory();
            Notify("已复制正文，未发送。");
        }

        private void UpdateHistory()
        {
            history.Text = "历史 (" + current.History.Count + ")";
            history.Enabled = current.History.Count > 0;
        }

        private void SwitchContact()
        {
            var next = contacts.SelectedItem as Conversation;
            if (next == null || next == current) return;
            revision++;
#if QUICK_VISION
            if (current != null) StopVision();
#endif
#if QUICK_ATTACH
            if (current != null) global::QuickAttach.Detach(this);
#endif
            current = next;
            rendering = true;
            incoming.Text = current.Message;
            incoming.ClearUndo();
            rendering = false;
            Render();
            Notify("历史仅保存在内存中，退出后清除。");
        }

#if QUICK_VISION
        private Conversation visionContact;
        private string candidate;
        private Button review;

        private void StopVision()
        {
            visionContact = null;
            candidate = null;
            review.Visible = false;
            global::QuickVision.Stop(this);
        }

        private void OfferCandidate(string text)
        {
            if (IsDisposed || Disposing || visionContact == null || current != visionContact ||
                String.IsNullOrWhiteSpace(text)) return;
            if (text.Length > incoming.MaxLength) { Notify("识别候选过长，请手动核对并粘贴。"); return; }
            candidate = text;
            review.Visible = true;
            Notify("识别候选待核对，未确认方向和时间。");
        }

        private void ReviewCandidate()
        {
            if (candidate == null || current != visionContact) return;
            var target = current;
            int version = revision;
            string snapshot = candidate;
            bool occupied = incoming.TextLength > 0 || replies[0].TextLength > 0 || replies[1].TextLength > 0;
            using (var dialog = Dialog("核对识别候选 · " + target.Name, 324))
            {
                var prompt = new Label { Left = 14, Top = 12, Width = 322, Height = 50,
                    Text = occupied ? "已有来信或草稿，不会覆盖。请先处理现有内容。" :
                        "请核对联系人、收发方向和文字。候选不一定是最新消息。" };
                var preview = new TextBox { Left = 14, Top = 66, Width = 322, Height = 192,
                    Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = snapshot };
                var dismiss = new Button { Text = "忽略", Left = 14, Top = 274, Width = 80, Height = 32,
                    DialogResult = DialogResult.Ignore };
                var accept = new Button { Text = "确认是来信并填入", Left = 160, Top = 274, Width = 176,
                    Height = 32, Enabled = !occupied, DialogResult = DialogResult.OK };
                Style(dismiss, false);
                Style(accept, true);
                dialog.Controls.AddRange(new Control[] { prompt, preview, dismiss, accept });
                var result = dialog.ShowDialog(this);
                if (target != current || target != visionContact || snapshot != candidate || revision != version)
                { Notify("候选或会话已变化，未填入。请重新核对。"); return; }
                if (result == DialogResult.Ignore || (result == DialogResult.OK && !occupied))
                {
                    candidate = null;
                    review.Visible = false;
                    if (result == DialogResult.OK) Receive(snapshot);
                    else Notify("已忽略本次候选。");
                }
            }
        }
#endif

        private void Regenerate()
        {
            revision++;
            current.Message = incoming.Text;
            current.Generate();
            Render();
            Notify("");
        }

        private void UpdateRow(int slot)
        {
            sources[slot].Text = "建议 " + (slot + 1) + "  ·  " + current.Sources[slot];
            copies[slot].Enabled = !String.IsNullOrWhiteSpace(replies[slot].Text);
        }

        private void Render()
        {
            rendering = true;
            for (int index = 0; index < replies.Length; index++)
            {
                replies[index].Text = current.Replies[index];
                replies[index].ClearUndo();
                UpdateRow(index);
            }
            rendering = false;
            for (int index = 0; index < tones.Length; index++) Style(tones[index], current.Tone == index);
            UpdateHistory();
            bool risk = Templates.Important(current.Message);
            reminder.BackColor = risk ? Color.FromArgb(255, 235, 199) : Mist;
            reminder.ForeColor = risk ? Color.FromArgb(134, 62, 0) : Accent;
            reminder.Text = risk ? "  重要决定，请本人核实后再回复。" : "  仅生成建议 · 不自动发送";
#if QUICK_AI
            cloud.Enabled = !busy && !String.IsNullOrWhiteSpace(current.Message);
#endif
        }

#if QUICK_AI
        private async void GenerateCloud()
        {
            if (busy || String.IsNullOrWhiteSpace(current.Message)) return;
            var target = current;
            int request = revision;
            busy = true;
            cloud.Enabled = false;
            cloud.Text = "处理中…";
            try
            {
                string recent = target.RecentHistory();
                var pair = await global::QuickAi.GenerateAsync(this, target.Message, Templates.Tones[target.Tone],
                    target.Notes, recent);
                if (IsDisposed || request != revision || current != target) return;
                if (pair == null || pair.Length != 2 || String.IsNullOrWhiteSpace(pair[0]) || String.IsNullOrWhiteSpace(pair[1]))
                { Notify("未获取新建议，已保留原文。"); return; }
                revision++;
                for (int index = 0; index < 2; index++)
                {
                    target.Replies[index] = pair[index];
                    target.Sources[index] = "可编辑";
                }
                Render();
                Notify("已更新两条建议，请核对正文。");
            }
            catch (Exception) { if (request == revision) Notify("生成失败，已保留原文。"); }
            finally
            {
                busy = false;
                if (!IsDisposed)
                {
                    cloud.Text = "AI 建议…";
                    cloud.Enabled = !String.IsNullOrWhiteSpace(current.Message);
                }
            }
        }
#endif

        private Form Dialog(string title, int height)
        {
            return new Form { Text = title, StartPosition = FormStartPosition.CenterParent, Font = Font,
                FormBorderStyle = FormBorderStyle.FixedDialog, ClientSize = new Size(350, height),
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
        }

        private void AddContact()
        {
            using (var dialog = Dialog("新建联系人 · 输入称呼", 110))
            {
                var name = new TextBox { Left = 16, Top = 16, Width = 318, MaxLength = 36 };
                var confirm = new Button { Text = "确定", Left = 246, Top = 60, Width = 88, Height = 32,
                    DialogResult = DialogResult.OK };
                Style(confirm, true);
                dialog.Controls.AddRange(new Control[] { name, confirm });
                dialog.AcceptButton = confirm;
                if (dialog.ShowDialog(this) != DialogResult.OK || String.IsNullOrWhiteSpace(name.Text)) return;
                string key = name.Text.Trim();
                int index = contacts.FindStringExact(key);
                contacts.SelectedIndex = index < 0 ? contacts.Items.Add(new Conversation(key)) : index;
                incoming.Focus();
            }
        }

        private void History()
        {
            using (var dialog = Dialog(current.Name + " · 已复制记录", 380))
            {
                var list = new ListBox { Left = 14, Top = 14, Width = 322, Height = 140 };
                var detail = new TextBox { Left = 14, Top = 164, Width = 322, Height = 200,
                    Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
                list.Items.AddRange(current.History.ToArray());
                list.SelectedIndexChanged += delegate {
                    var item = list.SelectedItem as HistoryItem;
                    if (item != null) detail.Text = "来信\r\n" + item.Message + "\r\n\r\n已复制草稿（不代表已发送）\r\n" + item.Body;
                };
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                dialog.Controls.AddRange(new Control[] { list, detail });
                dialog.ShowDialog(this);
            }
        }
    }
}
