using System;
using System.Drawing;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal static class Ui
    {
        internal static readonly Color Ink = Color.FromArgb(29, 48, 62);
        internal static readonly Color Green = Color.FromArgb(0, 108, 86);

        internal static Button Button(string text, bool primary = false)
        {
            var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(78, 34),
                BackColor = primary ? Green : Color.FromArgb(237, 244, 243), ForeColor = primary ? Color.White : Ink,
                FlatStyle = FlatStyle.Flat, Padding = new Padding(6, 2, 6, 2), UseMnemonic = false };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        internal static Label Label(string text, int width)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(width, 0),
                UseMnemonic = false, Margin = new Padding(4, 8, 4, 8), ForeColor = Ink };
        }

        internal static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty, WrapContents = false };
            row.Controls.AddRange(controls);
            return row;
        }
    }

    internal sealed class ConsoleWindow : Form
    {
        internal readonly ComboBox Mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
        internal readonly TextBox Account = new TextBox { Width = 180, MaxLength = 64, AccessibleName = "本机账号档案" };
        internal readonly TextBox Contact = new TextBox { Width = 180, MaxLength = 64, AccessibleName = "会话范围" };
        internal readonly CheckBox Group = new CheckBox { Text = "群聊", AutoSize = true };
        internal readonly CheckBox Consent = new CheckBox { Text = "已核对平台许可，允许本次本机识别", AutoSize = true };
        internal readonly Button Start = Ui.Button("启用所选范围", true);
        internal readonly Button Pause = Ui.Button("全部暂停");
        internal readonly Button Exit = Ui.Button("退出");
        internal readonly Button Next = Ui.Button("模拟新来信");
        internal readonly Button Switch = Ui.Button("模拟切窗");
        internal readonly Label Status = Ui.Label("未启用  ·  未读取聊天", 720);
        internal readonly Label Hint = Ui.Label("", 610);
        internal readonly TabControl Tabs = new TabControl { Dock = DockStyle.Fill };
        internal readonly TabPage Session = new TabPage("会话演练") { BackColor = Color.White };
        internal bool AssistantOnly { get { return Mode.SelectedIndex >= 2 && Mode.Text.StartsWith("普通微信", StringComparison.Ordinal); } }
        private readonly FlowLayoutPanel settings = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true,
            FlowDirection = FlowDirection.TopDown, Padding = new Padding(22), WrapContents = false };
        private readonly DesktopModules modules;
        private DesktopScope scope;

        internal ConsoleWindow(DesktopModules modules)
        {
            this.modules = modules;
            Text = "IM-Helper  ·  控制台";
            Font = new Font("Microsoft YaHei UI", 10);
            BackColor = Color.White;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(880, 670);
            MinimumSize = new Size(710, 530);
            Padding = new Padding(16);
            var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8) };
            header.Controls.AddRange(new Control[] { Pause, Exit, Status });
            Controls.Add(Tabs); Controls.Add(header);
            var home = new TabPage("插件与范围") { BackColor = Color.White };
            home.Controls.Add(settings); Tabs.TabPages.Add(home);
            Mode.Items.AddRange(new object[] { "离线演练  /  虚构会话", "本地工具  /  不观察" });
            foreach (string name in modules.Observers.Keys) Mode.Items.Add(name);
            Mode.SelectedIndexChanged += delegate { SetMode(); };
            var title = Ui.Label("选择工作方式", 600);
            title.Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
            settings.Controls.AddRange(new Control[] { title, Mode, Hint,
                Ui.Row(Ui.Label("本机账号档案", 110), Account, Ui.Label("会话范围", 100), Contact, Group),
                Consent, Start, Ui.Label("普通微信实机待验证：W1 窗口、W2 识别、W3 发送、W4 托管、W5 动态、W6 未读、W7 群聊。", 600), Ui.Label("隐私与费用", 600),
                Ui.Label("启用范围不授予云处理、画像、发送、托管、训练或动态访问权限。工具操作需另行授权。\n暂停将清空侧栏并关闭工具页；已执行操作和已启动的云任务不会自动撤回。", 600),
                Ui.Label("关闭窗口仅隐藏到托盘，观察不会停止。如需停止，请点“全部暂停”或“退出”。", 600) });
            Mode.SelectedIndex = 0;
            foreach (var field in new[] { Account, Contact }) field.TextChanged += delegate { Consent.Checked = false; };
            Group.CheckedChanged += delegate { Consent.Checked = false; };
            var demoTools = Ui.Row(Next, Switch); demoTools.Dock = DockStyle.Top;
            Session.Controls.Add(demoTools);
            Tabs.SelectedIndexChanged += delegate { LoadPage(); };
        }

        private void SetMode()
        {
            Consent.Checked = false;
            Start.Text = AssistantOnly ? "开始选窗（15 秒）" : "启用所选范围";
            Consent.Visible = Mode.SelectedIndex >= 2;
            Account.Enabled = Contact.Enabled = Group.Enabled = Mode.SelectedIndex != 0;
            if (AssistantOnly)
            {
                Consent.Text = "仅允许核对已打开的前台文件传输助手独立窗，不授权发送";
                Hint.Text = "请在已打开的文件传输助手独立窗按 Ctrl + Alt + F8 冻结候选，再保持前台按 Ctrl + Alt + F9 独立确认。\n每步限 15 秒，不扫描、不切窗；失焦即作废。仅核验身份，不读消息、不提交。";
                return;
            }
            Consent.Text = "已核对平台许可，允许本次本机识别";
            Hint.Text = Mode.SelectedIndex == 0 ? "仅用内置样例，复制写入模拟缓冲区，不访问微信、网络或系统剪贴板。" :
                Mode.SelectedIndex == 1 ? "填写本地档案及联系人或群的唯一编号。启用后打开对应工具页。" :
                "允许所选插件在本机观察指定范围内的可见聊天。未读发现需要另行授权。\n窗口标题不代表身份；身份未核验时仅本机预览，不入库、不出机。";
        }

        internal void Picking(bool pending) { settings.Enabled = !pending; }

        internal void Bind(DesktopScope value)
        {
            scope = value;
            Tabs.SelectedIndex = 0;
            while (Tabs.TabCount > 1)
            {
                var page = Tabs.TabPages[1]; Tabs.TabPages.Remove(page);
                if (page != Session) page.Dispose();
            }
            settings.Enabled = value == null;
            Consent.Checked = false;
            if (value == null) return;
            if (AssistantOnly || value.AuthorizedWindow != IntPtr.Zero || value.SelectedWindow != null ||
                (!value.Synthetic && value.Contact == "文件传输助手"))
            {
                if (modules.Pages.ContainsKey("微信设备"))
                {
                    Tabs.TabPages.Add(new TabPage("微信设备") { BackColor = Color.White });
                    Tabs.SelectedIndex = 1;
                }
                return;
            }
            if (Mode.SelectedIndex != 1)
            {
                Session.Text = value.Synthetic ? "会话演练" : "当前会话";
                Next.Visible = Switch.Visible = value.Synthetic;
                Tabs.TabPages.Add(Session); Tabs.SelectedTab = Session;
            }
            if (!value.Synthetic)
                foreach (string name in modules.Pages.Keys) Tabs.TabPages.Add(new TabPage(name) { BackColor = Color.White });
        }

        private void LoadPage()
        {
            var page = Tabs.SelectedTab;
            if (scope == null || scope.Stop.IsCancellationRequested || Tabs.SelectedIndex <= 0 ||
                page == Session || page.Controls.Count != 0) return;
            try
            {
                var view = modules.Pages[page.Text](scope);
                view.Dock = DockStyle.Fill;
                page.Controls.Add(view);
            }
            catch (Exception error)
            {
                Audit.Write("page_failed type=" + error.GetType().Name);
                page.Controls.Add(Ui.Label("未能载入工具，请暂停并核对本地配置。", 500));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !Session.IsDisposed) Session.Dispose();
            base.Dispose(disposing);
        }
    }
}
