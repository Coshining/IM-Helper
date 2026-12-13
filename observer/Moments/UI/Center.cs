using System;
using System.Linq;
using System.Windows.Forms;

namespace IMHelper.Moments
{
    internal sealed partial class MomentsPanel
    {
        readonly ComboBox filter = Choice(), correct = Choice(), reports = Choice();
        readonly ListBox list = Rows(), highlights = Rows();
        readonly TextBox detail = Box(110), summary = Box(76), comment = Box(48), draft = Box(48);
        readonly CheckBox verified = Toggle("已核实作者和私聊对象一致", false);
        readonly Label target = Caption("");
        readonly DateTimePicker reminder = new DateTimePicker { Format = DateTimePickerFormat.Custom,
            CustomFormat = "MM-dd HH:mm", Width = 140, Value = DateTime.Now.AddHours(1) };
        Post current;
        int variant;
        bool rendering;

        static ComboBox Choice() { return new ComboBox { Width = 168, DropDownStyle = ComboBoxStyle.DropDownList }; }
        static ListBox Rows() { return new ListBox { Width = 620, Height = 125, HorizontalScrollbar = true }; }
        static TextBox Box(int height)
        {
            return new TextBox { Width = 620, Height = height, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        }

        void Edit(Action<Post> action)
        {
            if (current == null || !book.Posts.Contains(current)) return;
            action(current); Save();
        }

        void BuildList()
        {
            var page = Page("动态中心");
            filter.Items.Add("全部意向"); filter.Items.AddRange(Enum.GetNames(typeof(Intent))); filter.SelectedIndex = 0;
            correct.Items.Add("自动判断"); correct.Items.AddRange(Enum.GetNames(typeof(Intent)));
            filter.SelectedIndexChanged += (sender, args) => RefreshViews();
            Row(page, filter, Command("手动检查", () => { due = DateTime.Now; Tick(); }),
                Command("标为已读", () => Edit(post => post.Read = true)),
                Command("收藏 / 取消", () => Edit(post => post.Star = !post.Star)),
                Command("处理 / 重开", () => Edit(post => { post.Done = !post.Done; post.Read = true; })));
            page.Controls.Add(list);
            list.SelectedIndexChanged += (sender, args) => { if (!rendering) SelectPost(list.SelectedItem as Post); };
            page.Controls.Add(detail);
            Row(page, correct, Command("纠正意向", () => Edit(post => {
                if (book.Rules.Analyze) post.Correction = correct.SelectedIndex <= 0 ? (Intent?)null : (Intent)(correct.SelectedIndex - 1);
            })), reminder, Command("稍后提醒", () => Edit(post => {
                if (reminder.Value <= DateTime.Now) return;
                post.Remind = reminder.Value; post.Done = post.Ignored = false;
            })));
            Row(page, Command("忽略 / 恢复", () => Edit(post => post.Ignored = !post.Ignored)),
                Command("关闭此作者", Mute), Command("删除动态", () => {
                    var item = current;
                    if (item != null && Confirm("删除该动态及其评论、草稿和日报引用？")) { book.Posts.Remove(item); Save(); }
                }));
            Row(page, Caption("评论候选"), Command("改写", Rewrite), Command("复制评论正文", () => CopyBody(comment)),
                Command("跳过 / 恢复", () => Edit(post => post.Skip = !post.Skip)));
            page.Controls.Add(comment);
            target.Text = group ? "群聊不可关联" : "私聊对象：" + contact;
            page.Controls.Add(target);
            Row(page, verified, Command("用于本次建议", CreateDraft), Command("复制草稿", () => CopyBody(draft)),
                Command("解除关联", ClearDraft));
            page.Controls.Add(Caption("仅本次云端生成 · 需核对出机预览及费用 · 不自动发送"));
            page.Controls.Add(draft);
        }

        void Mute()
        {
            if (current == null) return;
            string author = current.Author;
            if (!Confirm("关闭此作者并清除其动态和引用？")) return;
            Cancel();
            var rules = book.Rules;
            rules.Exclude = rules.Exclude.Concat(new[] { author }).Distinct().ToArray();
            excluded.Text = String.Join("，", rules.Exclude);
            book.Configure(rules, DateTime.Now); Save();
        }

        void Rewrite()
        {
            if (current == null) return;
            var candidates = current.Comments(book.Rules);
            if (candidates.Length > 0) comment.Text = candidates[++variant % candidates.Length];
        }

        partial void RevokeSuggestion();
        partial void RequestSuggestion();
        partial void ValidateSuggestion();

        void ClearDraft()
        {
            RevokeSuggestion();
            verified.Checked = false; draft.Clear(); draft.ClearUndo(); draft.ReadOnly = true;
        }

        void CreateDraft()
        {
            if (current == null) return;
            if (!synthetic) { RequestSuggestion(); return; }
            draft.Text = current.Draft(book, contact, group, verified.Checked, true);
            verified.Checked = false; draft.ReadOnly = draft.Text == "";
            if (draft.ReadOnly) state.Text = "请核实私聊对象，并选择已完整检查、未忽略的动态";
        }

        void CopyBody(TextBox body)
        {
            if (body == draft) ValidateSuggestion();
            if (synthetic || current == null || !book.Posts.Contains(current) || body.ReadOnly || String.IsNullOrWhiteSpace(body.Text)) return;
            try { Clipboard.SetText(body.Text); state.Text = "已复制正文，未发送"; }
            catch (System.Runtime.InteropServices.ExternalException) { state.Text = "剪贴板忙，请重试"; }
        }

        void SelectPost(Post post, bool preserve = false)
        {
            current = post;
            if (!preserve) ClearDraft();
            detail.Clear(); comment.Clear(); comment.ClearUndo(); comment.ReadOnly = true;
            variant = 0; correct.SelectedIndex = 0;
            if (post == null) return;
            var reason = post.Reason ?? book.Rules.Reason(post.Author, post.Body);
            detail.Text = post.Author + "　" + post.Media + "　" + post.Published + "\r\n发现：" + post.First + " · " + reason +
                (post.Remind == default(DateTime) ? "" : " · 提醒：" + post.Remind) + "\r\n" + post.Body;
            if (!book.Rules.Analyze) return;
            var analysis = Analysis.Read(post.Body, book.Rules.Words);
            if (post.Correction.HasValue) correct.SelectedIndex = 1 + (int)post.Correction.Value;
            detail.Text += "\r\n" + post.Level(book.Rules) + " · " + (post.Correction.HasValue ? "本人纠正" : analysis.Reason) +
                " · " + analysis.Next + "\r\n证据：" + analysis.Evidence;
            comment.Text = post.Comments(book.Rules).FirstOrDefault() ?? "";
            comment.ReadOnly = comment.Text == "";
        }

        void BuildReports()
        {
            var page = Page("跟进日报");
            reports.SelectedIndexChanged += (sender, args) => ShowReport();
            Row(page, Caption("本地截止时间"), reports, Command("回到原动态", () => {
                var item = highlights.SelectedItem as Post;
                if (item == null) return;
                filter.SelectedIndex = 0; list.SelectedItem = item; tabs.SelectedIndex = 0;
            }));
            page.Controls.Add(summary); page.Controls.Add(highlights);
        }

        void ShowReport()
        {
            var report = reports.SelectedItem as Edition;
            highlights.Items.Clear();
            summary.Text = report == null ? "暂无日报" : report.Summary(book);
            if (report != null) highlights.Items.AddRange(report.Items(book));
        }

        void RefreshViews(bool preserveEdits = false)
        {
            var before = current;
            string edited = comment.Text;
            Status(); rendering = true;
            var selected = reports.SelectedItem;
            reports.Items.Clear(); reports.Items.AddRange(book.Editions.ToArray());
            if (selected != null) reports.SelectedItem = selected;
            if (reports.SelectedIndex == -1 && reports.Items.Count > 0) reports.SelectedIndex = 0;
            ShowReport();
            list.Items.Clear();
            list.Items.AddRange(book.Posts.Where(item => filter.SelectedIndex <= 0 ||
                item.Level(book.Rules) == (Intent)(filter.SelectedIndex - 1)).ToArray());
            if (current != null) list.SelectedItem = current;
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
            rendering = false;
            var selectedPost = list.SelectedItem as Post;
            bool preserve = preserveEdits && selectedPost != null && selectedPost == before && !selectedPost.Ignored;
            SelectPost(selectedPost, preserve);
            if (preserve && !comment.ReadOnly) comment.Text = edited;
        }
    }

    internal sealed partial class Post
    {
        public override string ToString()
        {
            string status = Ignored ? "已忽略" : Done ? "已处理" : "待跟进";
            return (Star ? "★ " : "") + (Verified ? Read ? "已读" : "未读" : "未完成") + " · " + status + "　" + Author +
                "　" + First.ToString("MM-dd HH:mm") + "　" + Media + " " + Body.Substring(0, Math.Min(60, Body.Length));
        }
    }
}
