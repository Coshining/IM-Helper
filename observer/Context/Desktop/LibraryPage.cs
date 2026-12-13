#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Context
{
    internal sealed class LibraryPage : ContextPage
    {
        readonly Knowledge library;
        readonly ComboBox versions = new ComboBox { Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly TextBox name = Field("库名", 125, "门店政策"), title = Field("文档名", 140, "营业时间"),
            publisher = Field("发布者", 115, "本人"), question = Field("问题", 170, "周六开门吗"), answer = Field("答案", 300),
            query = Field("关键词", 200, "周六开门吗"), details = Area("版本与原句", 155);
        readonly DateTimePicker until = new DateTimePicker { Value = DateTime.Today.AddDays(31), Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd HH:mm", Width = 180 };
        readonly CheckBox automatic = new CheckBox { Text = "允许依据此版进入托管判定", AutoSize = true };
        readonly CheckBox cloud = new CheckBox { Text = "允许托管问答原句发送给已授权模型", AutoSize = true };
        readonly CheckBox groupPublic = new CheckBox { Text = "本群可公开", AutoSize = true };
        Publication draft;

        internal LibraryPage(DesktopScope scope, Knowledge library) : base(scope)
        {
            this.library = library;
            Row(versions, Command("查看", Inspect), Command("停用", () => Revoke(false)), Command("删除", () => Revoke(true)));
            Row(Label("库名"), name, Label("文档名"), title, Label("发布者"), publisher);
            Row(Label("有效至"), until, automatic);
            cloud.Enabled = scope.VerifiedPlugin != null;
            groupPublic.Enabled = cloud.Enabled && scope.Group;
            Row(cloud, groupPublic);
            Row(Label("问"), question, Label("答"), answer);
            Row(Command("预览问答", () => Draft(Documents.Answer(question.Text, answer.Text))),
                Command("导入文件", Import), Command("发布此草稿", Publish, true),
                Command("绑定此库", () => BindLibrary(name.Text)), Command("解除绑定", () => BindLibrary(null)));
            Row(query, Command("试查草稿", () => details.Text = library.Preview(CurrentDraft(), query.Text).ToString()),
                Command("查已发布", () => details.Text = library.Search(name.Text, query.Text).ToString()));
            Row(details);
            foreach (Control field in new Control[] { name, title, publisher, question, answer }) field.TextChanged += InvalidateDraft;
            until.ValueChanged += InvalidateDraft;
            automatic.CheckedChanged += InvalidateDraft;
            cloud.CheckedChanged += InvalidateDraft;
            groupPublic.CheckedChanged += InvalidateDraft;
            Reload();
        }

        void BindLibrary(string value)
        {
            if (value != null && !Confirm("允许在本会话的模型请求预览中检索「" + value + "」当前及后续发布的资料？\n实际出机须另行确认。")) return;
            library.Bind(value); Reload();
        }

        void Reload()
        {
            draft = null; details.Clear(); versions.Items.Clear();
            versions.Items.AddRange(library.List());
            if (versions.Items.Count > 0) versions.SelectedIndex = 0;
            Status.Text = "已发布 " + versions.Items.Count + " 份  ·  生成绑定：" + (library.Bound() ?? "未绑定");
        }

        void InvalidateDraft(object sender, EventArgs args)
        {
            if (draft == null) return;
            draft = null; details.Clear(); Status.Text = "内容已修改，请重新预览。";
        }

        async void Import()
        {
            Lifetime.Begin();
            try
            {
                var path = Choose("知识文档|*.txt;*.md;*.docx;*.pdf");
                if (path == null) return;
                draft = null; details.Clear(); Enabled = false;
                Status.Text = "正在解析本机文件…";
                var parts = await Task.Run(() => Documents.Import(path), Stop);
                if (Stop.IsCancellationRequested) return;
                title.Text = Path.GetFileName(path);
                Draft(parts);
            }
            catch (Exception error) { Report(error); }
            finally { Lifetime.End(); if (!Stop.IsCancellationRequested) Enabled = true; }
        }

        void Draft(Passage[] parts)
        {
            draft = library.Draft(name.Text, title.Text, publisher.Text, parts, until.Value, automatic.Checked, cloud.Checked, groupPublic.Checked);
            Status.Text = "草稿 v" + (draft.Version + 1) + "  ·  " + parts.Length + " 个片段，未发布";
            ShowParts(draft);
        }

        Publication CurrentDraft()
        {
            if (draft == null) throw new ContextError("请先预览草稿。");
            return draft;
        }

        void Publish()
        {
            var item = CurrentDraft();
            if (!Confirm("发布「" + item.Library + " / " + item.Name + "」v" + (item.Version + 1) + " 并替换本会话同名旧版？" +
                (item.Cloud ? "\n允许托管问答原句出机。" : "\n不允许托管问答出机。") + (item.GroupPublic ? "\n允许本群公开。" : ""))) return;
            library.Publish(item); Reload();
            cloud.Checked = groupPublic.Checked = automatic.Checked = false;
        }

        Publication Selected()
        {
            var selected = versions.SelectedItem as Publication;
            if (selected == null) throw new ContextError("请选择文档。");
            return selected;
        }

        void ShowParts(Publication item)
        {
            details.Text = "文档 ID：" + item.Id + " · " + item.Publisher + " · 有效至 " +
                new DateTime(item.Until, DateTimeKind.Utc).ToLocalTime() + "\r\nSHA-256：" + item.Hash + "\r\n" +
                string.Join("\r\n", item.Parts.Select(part => part.Location + "　" + part.Text));
        }

        void Inspect()
        {
            var item = Selected();
            draft = null; name.Text = item.Library; title.Text = item.Name; publisher.Text = item.Publisher;
            until.Value = new DateTime(item.Until, DateTimeKind.Utc).ToLocalTime(); automatic.Checked = item.Automatic;
            cloud.Checked = item.Cloud; groupPublic.Checked = item.GroupPublic;
            Status.Text = item.ToString(); ShowParts(item);
        }

        void Revoke(bool delete)
        {
            var item = Selected();
            if (!delete || Confirm("永久删除本机文档「" + item.Name + "」及其片段？")) { library.Revoke(item.Stamp, delete); Reload(); }
        }
    }
}
#endif
