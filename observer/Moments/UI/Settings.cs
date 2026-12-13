using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IMHelper.Moments
{
    internal sealed partial class MomentsPanel
    {
        TextBox excluded;

        FlowLayoutPanel Page(string title)
        {
            var page = new TabPage(title) { UseVisualStyleBackColor = true };
            var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill,
                WrapContents = false, AutoScroll = true, Padding = new Padding(8) };
            page.Controls.Add(panel); tabs.TabPages.Add(page);
            return panel;
        }

        static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, UseMnemonic = false, Padding = new Padding(0, 6, 0, 0) };
        }

        static void Row(Control panel, params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            row.Controls.AddRange(controls); panel.Controls.Add(row);
        }

        Button Command(string label, Action action)
        {
            var button = new Button { Text = label, AutoSize = true, MinimumSize = new System.Drawing.Size(70, 30) };
            button.Click += (sender, args) => { if (Active) action(); };
            return button;
        }

        static CheckBox Toggle(string title, bool value)
        {
            return new CheckBox { AutoSize = true, Checked = value, Text = title, UseMnemonic = false };
        }

        static TextBox Field(Control page, string label, string value)
        {
            var field = new TextBox { Text = value, Width = 390 };
            var caption = Caption(label); caption.AutoSize = false; caption.Width = 165; caption.Height = 30;
            Row(page, caption, field);
            return field;
        }

        static DateTimePicker Clock(int minute)
        {
            return new DateTimePicker { Width = 85, Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm",
                ShowUpDown = true, Value = DateTime.Today.AddMinutes(minute) };
        }

        static string[] Terms(TextBox field)
        {
            return field.Text.Split(',', '，', '、', ';', '；').Select(text => text.Trim()).Where(text => text != "").Distinct().ToArray();
        }

        void BuildSettings()
        {
            var page = Page("授权与设置");
            var rules = book.Rules;
            var enable = Toggle("允许读取本账号可见朋友圈并加密保留命中动态 7 天", rules.Enabled);
            var idle = Toggle("空闲 30 秒后允许自动打开、刷新和翻页（可能改变焦点）", rules.Idle);
            var both = Toggle("关注的人且命中关键词（未勾选为或）", rules.Both);
            var analyze = Toggle("本机意向分析及评论建议", rules.Analyze);
            var notify = Toggle("Windows 提醒", rules.Notify);
            var daily = Toggle("启用日报", rules.Daily);
            var silent = Toggle("日报静默", rules.SilentDaily);
            var interval = new NumericUpDown { Width = 80, Minimum = 1, Maximum = 1440, Value = rules.Interval };
            var cooldown = new NumericUpDown { Width = 80, Minimum = 1, Maximum = 1440, Value = rules.Cooldown };
            var from = Clock(rules.From); var until = Clock(rules.Until); var cutoff = Clock(rules.Cutoff);
            page.Controls.Add(Caption("微信 4.2.1.11 · W5 实机待验证 · 使用前须核对平台许可和数据权利"));
            Row(page, enable); Row(page, idle);
            var identity = Field(page, "账号控件 ID", rules.AccountControl);
            var author = Field(page, "作者控件 ID", rules.AuthorControl);
            Row(page, Command("检查 W5 控件", () => Diagnose(identity.Text.Trim(), author.Text.Trim())));
            var prefix = Field(page, "稳定动态 ID 前缀（选填）", rules.StablePrefix);
            var people = Field(page, "关注名单（逗号分隔）", String.Join("，", rules.Follow));
            var words = Field(page, "业务关键词", String.Join("，", rules.Words));
            excluded = Field(page, "排除作者", String.Join("，", rules.Exclude));
            var blocked = Field(page, "排除词", String.Join("，", rules.Blocked));
            Row(page, both, analyze);
            Row(page, Caption("检查间隔（分钟）"), interval, Caption("最短提醒间隔（分钟）"), cooldown);
            Row(page, notify, from, Caption("至"), until);
            Row(page, daily, cutoff, silent);
            Row(page, Command("应用设置", () => {
                var updated = new Rules { Enabled = enable.Checked, Idle = idle.Checked, Both = both.Checked,
                    Follow = Terms(people), Words = Terms(words), Exclude = Terms(excluded), Blocked = Terms(blocked),
                    Notify = notify.Checked, Daily = daily.Checked, SilentDaily = silent.Checked, Analyze = analyze.Checked,
                    Interval = (int)interval.Value, Cooldown = (int)cooldown.Value, From = (int)from.Value.TimeOfDay.TotalMinutes,
                    Until = (int)until.Value.TimeOfDay.TotalMinutes, Cutoff = (int)cutoff.Value.TimeOfDay.TotalMinutes,
                    AuthorControl = author.Text.Trim(), AccountControl = identity.Text.Trim(), StablePrefix = prefix.Text.Trim() };
                if (updated.Enabled && (updated.AccountControl == "" || updated.AuthorControl == "" ||
                    (updated.Both ? updated.Follow.Length * updated.Words.Length == 0 : updated.Follow.Length + updated.Words.Length == 0)))
                { state.Text = "请填写已核验的账号、作者控件 ID 及有效的关注范围"; return; }
                if (book.Rules.Enabled && !updated.Enabled && !Confirm("撤销授权并清除本账号动态、日报及草稿？")) return;
                Cancel();
                book.Configure(updated, DateTime.Now);
                if (updated.Enabled) book.Status = "等待空闲检查";
                due = DateTime.Now;
                if (Save() && updated.Enabled) tabs.SelectedIndex = 0;
            }), Command("清空记录", () => {
                if (!Confirm("清空本账号全部动态、断点和日报？下次检查将重建基线。")) return;
                Cancel();
                var active = book.Rules; book = new Book(); book.Configure(active, DateTime.Now);
                if (active.Enabled) book.Status = "已清空，等待建立基线";
                due = DateTime.Now; Save();
            }));
        }

        bool Confirm(string message)
        {
            return !synthetic && MessageBox.Show(this, message, "朋友圈", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes && Active;
        }

        async void Diagnose(string accountId, string authorId)
        {
            if (synthetic || !Active) return;
            if (book.Rules.Enabled || running != null) { state.Text = "监控期间不能单独诊断"; return; }
            bool allowed = Confirm("仅本次检查已打开的微信及朋友圈控件结构？不读取正文、昵称或账号值，不改变窗口位置。请先核对适用许可。");
            if (!allowed || !Active || running != null || book.Rules.Enabled) return;
            using (var source = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                running = source;
                source.CancelAfter(10000);
                var token = source.Token;
                try
                {
                    var result = await Task.Run(() => Compatibility.Check(allowed, synthetic, token,
                        () => Compatibility.Inspect(accountId, authorId, token)));
                    if (Active && !book.Rules.Enabled) state.Text = "W5 结构诊断（不代表实测通过）\r\n" + result;
                }
                finally { running = null; }
            }
        }
    }
}
