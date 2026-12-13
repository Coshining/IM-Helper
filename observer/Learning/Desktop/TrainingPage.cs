using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IMHelper.Learning
{
    internal sealed partial class TrainingPage : UserControl
    {
        readonly string account, contact;
        readonly bool demo;
        readonly CancellationTokenSource lifetime;
        readonly Func<Journal> open;
        readonly Action invalidate;
        readonly LearningAccess.Session session;
        readonly Func<bool> allowed;
        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(6), ForeColor = Color.DarkSlateGray };
        readonly TextBox self = Box(), aliases = Box(), mapping = Box(), start = Box(), end = Box();
        readonly TextBox first = Box(110, true), card = Box(92), summary = Box(100, true);
        readonly DataGridView grid = new DataGridView { Width = 610, Height = 225, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window };
        ImportRules rules;
        Samples prepared;
        string source;
        Journal store;
        Workflow flow;

        internal TrainingPage(string account, string contact, bool demo, CancellationToken stop, Func<Journal> open, Action invalidate,
            LearningAccess.Session session = null, Func<bool> allowed = null)
        {
            this.session = session; this.allowed = allowed;
            this.account = account; this.contact = contact; this.demo = demo; this.open = open; this.invalidate = invalidate;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
            Controls.Add(tabs); Controls.Add(status);
            self.Text = account; mapping.Text = ImportRules.Columns;
            var import = Page("1  本机导入");
            Note(import, (demo ? "合成演练，仅内存预览" : "仅本次选定的普通私聊") + "  ·  " + account + "  /  " + contact);
            Field(import, "本人发言标识", self);
            Field(import, "脱敏姓名（逗号分隔）", aliases);
            Field(import, "字段映射（末列可省）", mapping);
            Field(import, "起始时间（选填）", start);
            Field(import, "截止时间（选填）", end);
            Note(import, "UTF-8 CSV / JSONL，每行一条。会话＝对方标识，发言人须与身份一致。仅本人核实的真人私聊可标 private.text。排除其他联系人、敏感会话和未确认草稿。");
            var template = Box(88, true); template.Text = Template(); import.Controls.Add(template);
            Commands(import, ButtonFor(demo ? "演练预览" : "选择授权文件并预览", Preview), ButtonFor("取消整批预览", Discard));
            Note(import, "前 20 条及异常行（仅本机）"); import.Controls.Add(first);
            var review = Page("2  样本与风格");
            Note(review, "对照原文修订或排除；仅保留本人真实回复。按完整片段约 80/10/10 拆分。");
            review.Controls.Add(grid);
            Commands(review, ButtonFor("确认配对，提炼风格卡", Prepare), ButtonFor("撤销预览", Discard));
            review.Controls.Add(summary);
            Note(review, "风格卡 · 提示词与示例，未训练权重。批准前可编辑。"); review.Controls.Add(card);
            if (!demo)
            {
                Commands(review, ButtonFor("批准并加密保存到本机", Accept), ButtonFor("仅此私聊启用风格卡", () => Bind(Workflow.Style)));
                CloudPage(); EvaluationPage(); CleanupPage();
            }
            status.Text = demo ? "演练模式不读取文件、不联网、不保存。" : "未联网。重启后在任务页读取本机记录，再查询原任务。";
        }

        string Template()
        {
            return ImportRules.Columns + "\r\n" + contact + "," + contact + ",false,2026-01-02T10:00:00+08:00,private.text,能发文字吗？,1\r\n" +
                contact + "," + account + ",true,2026-01-02T10:01:00+08:00,private.text,行，我整理好发你。,2";
        }

        void Discard()
        {
            prepared = null; grid.DataSource = null; first.Clear(); summary.Clear(); card.Clear();
            status.Text = "已取消本地预览，未修改已批准的任务。";
        }

        void Preview()
        {
            Discard();
            rules = new ImportRules { Account = account, Only = contact, Self = self.Text.Trim(), Mapping = mapping.Text.Trim(),
                Names = aliases.Text.Split(',', '，').Select(name => name.Trim()).ToArray() };
            if (start.TextLength > 0) rules.Start = ImportRules.Time(start.Text.Trim());
            if (end.TextLength > 0) rules.End = ImportRules.Time(end.Text.Trim());
            string input = Template();
            bool json = false;
            if (!demo)
            {
                using (var pick = new OpenFileDialog { Filter = "历史消息|*.csv;*.jsonl", RestoreDirectory = true })
                {
                    if (pick.ShowDialog(this) != DialogResult.OK || !AccessibleNow()) return;
                    if (new FileInfo(pick.FileName).Length > 16777216) throw new InvalidOperationException("每批最多 16 MB。");
                    json = String.Equals(Path.GetExtension(pick.FileName), ".jsonl", StringComparison.OrdinalIgnoreCase);
                    input = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(pick.FileName)).TrimStart('\uFEFF');
                }
            }
            source = (json ? "JSONL " : "CSV ") + Privacy.Hash(input) + " " + rules.Start.ToString("o") + " / " + rules.End.ToString("o");
            var report = HistoryImport.Preview(new StringReader(input), json, rules);
            if (!AccessibleNow()) return;
            first.Lines = report.First.Concat(report.Issues).ToArray();
            grid.DataSource = report.Examples;
            foreach (DataGridViewColumn column in grid.Columns)
            {
                column.ReadOnly = column.Name == "Before" || column.Name == "Source";
                column.HeaderText = column.Name == "Source" ? "原行" : column.Name == "Before" ? "清洗前" :
                    column.Name == "Input" ? "对方来信" : column.Name == "Reply" ? "本人回复" : "排除";
                column.FillWeight = column.Name == "Exclude" ? 36 : column.Name == "Source" ? 50 : 120;
            }
            status.Text = String.Format("共 {0} 行，{1} 个配对，{2} 项异常或过滤。下一步：样本与风格。", report.Count, report.Examples.Count, report.Issues.Count);
        }

        Samples Reviewed()
        {
            Workflow.Require(grid.DataSource != null, "请先预览历史文件。");
            grid.EndEdit(); BindingContext[grid.DataSource].EndCurrentEdit();
            return new Samples((System.Collections.Generic.List<Example>)grid.DataSource, rules);
        }

        void Prepare()
        {
            prepared = Reviewed(); card.Text = prepared.Card();
            summary.Lines = prepared.Items.GroupBy(item => item.Set).Select(group => group.Key + " " + group.Count()).Concat(prepared.Removed)
                .Concat(prepared.Items.Select(item => item.Origin + " " + item.Set + "：" + item.Input + " → " + item.Reply)).ToArray();
            status.Text = "已生成本地提示词。请核对拆分、脱敏及禁用表达。";
        }

        void Accept()
        {
            Workflow.Require(prepared != null && Bailian.Json(Reviewed().Items).SequenceEqual(Bailian.Json(prepared.Items)), "请先基于最新样本重新提炼。");
            Workflow.Require(Privacy.Clean(card.Text, rules.Names.Concat(new[] { account, contact, rules.Self })) == card.Text, "请脱敏风格卡。");
            if (!Ask("确认有权使用此单聊、方向及真人回复均正确，仅加密保存本机？")) return;
            LoadStore(); flow.Accept(prepared, source, card.Text); Discard(); Display();
        }

        void LoadStore()
        {
            lifetime.Token.ThrowIfCancellationRequested();
            store = open(); flow = new Workflow(store);
        }

        bool Ask(string text)
        {
            return MessageBox.Show(this, text, "本人确认 · " + account + " / " + contact, MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes && AccessibleNow();
        }

        bool AccessibleNow()
        {
            return !IsDisposed && !lifetime.IsCancellationRequested && (allowed == null || allowed());
        }

        void Track(Action action)
        {
            if (session == null) action(); else session.Run(action);
        }

        FlowLayoutPanel Page(string title)
        {
            var tab = new TabPage(title);
            var area = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill,
                AutoScroll = true, Padding = new Padding(8), BackColor = SystemColors.Window };
            tab.Controls.Add(area); tabs.TabPages.Add(tab); return area;
        }

        static TextBox Box(int height = 0, bool readOnly = false)
        {
            return new TextBox { Width = height == 0 ? 395 : 610, Multiline = height != 0, ReadOnly = readOnly,
                ScrollBars = height == 0 ? ScrollBars.None : ScrollBars.Vertical, Height = height == 0 ? 28 : height };
        }

        static void Note(Control area, string text)
        {
            area.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(605, 0), Padding = new Padding(1, 5, 0, 3) });
        }

        static void Field(Control area, string name, Control control)
        {
            Commands(area, new Label { Text = name, Width = 198, Height = 28, TextAlign = ContentAlignment.MiddleLeft }, control);
        }

        static void Commands(Control area, params Control[] controls)
        {
            var line = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(620, 0), Margin = Padding.Empty };
            line.Controls.AddRange(controls); area.Controls.Add(line);
        }

        Button ButtonFor(string name, Action action)
        {
            var button = new Button { AutoSize = true, Text = name, Padding = new Padding(4, 2, 4, 2) };
            button.Click += delegate {
                if (!AccessibleNow()) return;
                try { Track(action); }
                catch (Exception error) { Failure(error); }
            };
            return button;
        }

        void Failure(Exception error)
        {
            if (IsDisposed || lifetime.IsCancellationRequested) return;
            status.Text = error is InvalidOperationException && error.TargetSite != null && error.TargetSite.DeclaringType.Assembly == typeof(Workflow).Assembly ?
                error.Message : "操作失败，请核实格式、加密存储和云端记录。结果不明请勿重提。";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && lifetime != null && !lifetime.IsCancellationRequested) lifetime.Cancel();
            if (disposing && session != null) session.Dispose();
            base.Dispose(disposing);
        }
    }
}
