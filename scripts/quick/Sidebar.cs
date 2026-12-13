using System;
using System.Drawing;
using System.Windows.Forms;

namespace Quick
{
    internal sealed partial class Sidebar : Form
    {
        private static readonly Color Accent = Color.FromArgb(0, 106, 92);
        private static readonly Color Mist = Color.FromArgb(222, 241, 235);
        private static readonly Color Ink = Color.FromArgb(28, 46, 53);
        private static readonly Color Muted = Color.FromArgb(79, 99, 107);
        private readonly Panel page = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly ComboBox contacts = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
        private readonly TextBox[] replies = new TextBox[2];
        private readonly Button[] copies = new Button[2], tones = new Button[3];
        private readonly Label[] sources = new Label[2];
        private Label status, reminder;
        private TextBox incoming;
        private Button history;
        private Conversation current;
        private bool rendering;
        private int revision;
#if QUICK_AI
        private Button cloud;
        private bool busy;
#endif

        internal Sidebar()
        {
            SuspendLayout();
            Text = "IM-Helper  ·  回复助手 v2";
            Font = new Font("Microsoft YaHei UI", 9.5f);
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(243, 246, 248);
            ForeColor = Ink;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            var area = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(396, Math.Min(674, area.Height - 66));
            Location = new Point(area.Right - Width - 12, area.Top + (area.Height - Height) / 2);
            Controls.Add(page);
            page.SuspendLayout();
            Caption("回复助手", 18, 8, 142, 34).Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
            Caption("仅本次会话", 177, 12, 95, 28).ForeColor = Muted;
            var pin = Add(new CheckBox { Text = "置顶", Checked = true }, 307, 12, 65, 28);
            pin.CheckedChanged += delegate { TopMost = pin.Checked; };
            Add(contacts, 18, 52, 116, 28);
            contacts.DropDownWidth = 320;
            Command("＋ 联系人", 139, 49, 80, AddContact);
            Command("资料", 224, 49, 56, EditNotes);
            history = Command("历史", 285, 49, 83, History);
            Caption("对方来信", 18, 92, 84, 30).Font = new Font(Font, FontStyle.Bold);
            Command("粘贴来信", 274, 91, 94, PasteMessage, true);
#if QUICK_ATTACH
            Integration(global::QuickAttach.Create(this, text => Receive(text), note => Notify(note)), 96, 91, 84);
#endif
#if QUICK_READ
            int readRevision = -1;
            var read = global::QuickRead.Create(this, text => {
                if (readRevision == revision) Receive(text);
                else Notify("会话或草稿已变更，未填入来信。");
            }, note => { if (readRevision == revision) Notify(note); });
            read.EnabledChanged += delegate { if (!read.Enabled) readRevision = revision; };
            Integration(read, 185, 91, 84);
#endif
            incoming = Editor("对方来信", 130, 80);
            incoming.TextChanged += delegate { if (!rendering) Regenerate(); };
#if QUICK_INTAKE
            var intake = global::QuickIntake.Create(this, text => Receive(text), note => Notify(note));
            intake.Text = "快捷取信";
            Integration(intake, 18, 216, 130);
#endif
#if QUICK_VISION
            var vision = global::QuickVision.Create(this, text => OfferCandidate(text), note => Notify(note));
            vision.Text = "本机识别";
            vision.Click += delegate { visionContact = current; };
            Integration(vision, 155, 216, 139);
            review = Command("核对识别候选", 18, 624, 350, ReviewCandidate);
            review.Visible = false;
            FormClosing += delegate { StopVision(); };
#endif
            Command("清空", 301, 216, 67, () => incoming.Clear());
            reminder = Caption("", 18, 250, 350, 30);
            for (int index = 0; index < tones.Length; index++)
            {
                int slot = index;
                tones[index] = Command(Templates.Tones[index], 18 + 74 * slot, 286, 72, () => {
                    if (current.Tone == slot) return;
                    current.Tone = slot;
                    Regenerate();
                });
            }
#if QUICK_AI
            cloud = Command("AI 建议…", 254, 286, 114, GenerateCloud);
#endif
            ReplyRow(0, 330);
            ReplyRow(1, 453);
            status = Caption("", 18, 575, 350, 46);
            status.ForeColor = Accent;
            contacts.SelectedIndexChanged += delegate { SwitchContact(); };
            contacts.Items.Add(new Conversation("默认会话"));
            contacts.SelectedIndex = 0;
            page.ResumeLayout();
            ResumeLayout();
            Shown += delegate { incoming.Focus(); };
        }

        private TControl Add<TControl>(TControl control, int left, int top, int width, int height) where TControl : Control
        {
            control.SetBounds(left, top, width, height);
            page.Controls.Add(control);
            return control;
        }

        private Label Caption(string text, int left, int top, int width, int height)
        {
            return Add(new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false, AutoEllipsis = true }, left, top, width, height);
        }

        private static void Style(Button button, bool primary)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = primary ? Accent : Color.White;
            button.ForeColor = primary ? Color.White : Accent;
            button.Cursor = Cursors.Hand;
        }

        private Button Command(string text, int left, int top, int width, Action action, bool primary = false)
        {
            var button = Add(new Button { Text = text }, left, top, width, 31);
            Style(button, primary);
            button.Click += delegate { action(); };
            return button;
        }

        private void Integration(Button button, int left, int top, int width)
        {
            button.AutoSize = false;
            Style(button, false);
            button.BackColor = Mist;
            Add(button, left, top, width, 31);
        }

        private TextBox Editor(string name, int top, int height)
        {
            var frame = Add(new Panel { BackColor = Color.White, Padding = new Padding(10, 8, 6, 8) }, 18, top, 350, height);
            var box = new TextBox { Multiline = true, AcceptsReturn = true, BorderStyle = BorderStyle.None,
                ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, ForeColor = Ink,
                Font = new Font(Font.FontFamily, 10.5f), AccessibleName = name, MaxLength = 12000 };
            frame.Controls.Add(box);
            return box;
        }

        private void ReplyRow(int slot, int top)
        {
            sources[slot] = Caption("", 18, top, 170, 31);
            sources[slot].ForeColor = Muted;
            Command("换一条", 194, top, 78, () => {
                if (String.IsNullOrWhiteSpace(current.Message)) { incoming.Focus(); return; }
                revision++;
                current.Next(slot);
                Render();
                Notify("已换成本地模板");
            });
            copies[slot] = Command("复制正文", 280, top, 88, () => CopyReply(slot), true);
            replies[slot] = Editor("建议 " + (slot + 1), top + 37, 73);
            replies[slot].TextChanged += delegate {
                if (rendering) return;
                revision++;
                current.Replies[slot] = replies[slot].Text;
                current.Sources[slot] = "已编辑";
                UpdateRow(slot);
            };
        }
    }
}
