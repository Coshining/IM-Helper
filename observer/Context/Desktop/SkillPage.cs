#if IMHELPER_APP
using System;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Context
{
    internal sealed class SkillPage : ContextPage
    {
        readonly Strategies strategies;
        readonly ComboBox versions = new ComboBox { Width = 265, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly TextBox editor = Area("新建策略", 112, true), preview = Area("安装预览", 112),
            incoming = Field("试跑来信", 295, "隔壁便宜两成"), analysis = Area("仅本人查看", 105), body = Area("候选正文", 48);
        Skill pending;

        internal SkillPage(DesktopScope scope, Strategies strategies) : base(scope)
        {
            this.strategies = strategies;
            Row(versions, Command("设为会话策略", () => SelectVersion(false), true), Command("设为账号默认", () => SelectVersion(true)));
            Row(Command("停用此会话", () => Change("")), Command("跟随账号", () => Change(null)),
                Command("回滚会话", () => Rollback(false)), Command("回滚账号", () => Rollback(true)), Command("停用默认", () => Change("", true)));
            Row(Command("导入目录", Folder), Command("导入 ZIP", Zip), Command("新建", NewSkill),
                Command("预览新建", () => Preview(Packages.Create(editor.Text))), Command("安装预览版本", Install, true));
            editor.Visible = false;
            Row(editor); Row(preview);
            Row(Label("来信"), incoming, Command("离线试跑所选版本", Run));
            Row(Label("内部判断")); Row(analysis); Row(Label("候选正文")); Row(body);
            versions.SelectedIndexChanged += delegate { ResetTrial(); pending = null; preview.Text = Selected().Preview(); };
            incoming.TextChanged += delegate { ResetTrial(); };
            editor.TextChanged += delegate { pending = null; preview.Clear(); };
            Reload();
        }

        void ResetTrial() { body.Clear(); analysis.Clear(); }

        void Reload()
        {
            pending = null; editor.Visible = false; ResetTrial(); preview.Clear(); versions.Items.Clear();
            versions.Items.AddRange(strategies.List());
            var current = strategies.Resolve();
            if (versions.Items.Count > 0) versions.SelectedIndex = current == null ? 0 : versions.FindStringExact(current.ToString());
            Status.Text = "当前生效：" + (current == null ? "无" : current.ToString());
        }

        Skill Selected()
        {
            var item = versions.SelectedItem as Skill;
            if (item == null) throw new ContextError("请先安装并选择策略。");
            return item;
        }

        void Folder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "选择含 SKILL.md 的目录", ShowNewFolderButton = false })
                if (dialog.ShowDialog(this) == DialogResult.OK && !Stop.IsCancellationRequested) Preview(Packages.Import(dialog.SelectedPath));
        }

        void Zip()
        {
            string path = Choose("策略包|*.zip");
            if (path != null) Preview(Packages.Import(path));
        }

        void NewSkill()
        {
            editor.Visible = true; pending = null; preview.Clear();
            editor.Text = "---\r\nname: my-reply\r\ndescription: 澄清需求\r\nmetadata:\r\n  version: 1\r\n  author: 本人\r\n---\r\n" +
                "先核对关键信息。\r\n判断：需求待确认\r\n依据：本轮来信\r\n下一步：询问细节\r\n风险：本人审核\r\n候选：可以说得更具体些吗？";
        }

        void Preview(Skill skill)
        {
            pending = skill; preview.Text = skill.Preview(); Status.Text = "待安装：" + skill;
        }

        void Install()
        {
            if (pending == null) throw new ContextError("请先导入或预览新建策略。");
            string name = pending.ToString(); strategies.Install(pending); Reload();
            versions.SelectedIndex = versions.FindStringExact(name);
        }

        void SelectVersion(bool account)
        {
            var selected = Selected();
            if (Confirm("允许「" + selected + "」在" + (account ? "本账号跟随默认策略的会话" : "本会话") +
                "中参与回复预览？实际出机需另行确认。")) Change(selected.Digest, account);
        }

        void Change(string digest, bool account = false) { strategies.Select(digest, account); Reload(); }
        void Rollback(bool account) { strategies.Rollback(account); Reload(); }

        void Run()
        {
            ResetTrial();
            var trial = Trial.Run(Selected(), incoming.Text);
            analysis.Text = trial.Analysis; body.Text = trial.Body;
            ScrollControlIntoView(body.Parent);
        }
    }
}
#endif
