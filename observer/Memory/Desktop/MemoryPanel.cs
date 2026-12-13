#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Memory
{
    internal sealed partial class MemoryPanel : FlowLayoutPanel
    {
        readonly DesktopScope scope;
        readonly MemoryBridge bridge;
        readonly TextBox plugin = Field("插件唯一编号", 148), title = Field("已核对的会话标题", 180);
        readonly TextBox newTitle = Field("新会话标题", 180);
        readonly CheckBox history = new CheckBox { Text = "保存核验后的历史（30 天）", AutoSize = true };
        readonly CheckBox profile = new CheckBox { Text = "向回复预览提供已确认画像和未决事项", AutoSize = true };
        readonly Label status = Ui.Label("未打开档案。请先核对账号、会话编号及插件。", 600);
        readonly Label coverage = Ui.Label("", 600);
        readonly FlowLayoutPanel body = new FlowLayoutPanel { AutoSize = true, WrapContents = false,
            FlowDirection = FlowDirection.TopDown, Visible = false };
        readonly ListBox messages = List("原始消息"), items = List("记忆与画像");
        readonly TextBox topic = Field("记忆主题", 190), content = Field("内容", 552), quotes = Field("来源原句", 552);
        readonly ComboBox kind = new ComboBox { Width = 155, DropDownStyle = ComboBoxStyle.DropDownList };
        HistoryView view;
        ProfileEntry[] entries;
        string archivePlugin;
        readonly Button cleanup;

        internal MemoryPanel(DesktopScope scope, MemoryBridge bridge, DesktopModules modules)
        {
            this.scope = scope;
            this.bridge = bridge;
            AutoScroll = true;
            WrapContents = false;
            Padding = new Padding(14);
            FlowDirection = FlowDirection.TopDown;
            if (scope.Synthetic || scope.Stop.IsCancellationRequested)
            {
                Controls.Add(Ui.Label("演练或暂停期间不访问真实档案。", 550));
                return;
            }
            Controls.Add(Ui.Label("本机账号：" + scope.Account + (scope.Group ? "    群编号：" : "    联系人编号：") + scope.Contact, 580));
            Controls.Add(Ui.Label("首次使用：填写插件编号与会话标题，确认新建后勾选所需权限并保存。已有档案可只填插件编号打开。", 580));
            Controls.Add(Ui.Label("关闭档案不撤权；停止保存和引用请选“全部撤销”。删除会话须经跨模块隐私确认，独立备注和已导出副本另管。", 580));
            Controls.Add(Ui.Label("插件须提供与当前身份凭证绑定的可信显示标题；缺失或冲突时不保存历史、不引用画像。请核对插件能力及改名情况。", 580));
            Controls.Add(Ui.Row(Ui.Label("插件编号", 90), plugin, Ui.Label("会话标题", 90), title));
            openCommands = Ui.Row(Command("打开档案", () => Open(false), true), Command("确认新建", () => Open(true)),
                Command("关闭档案", CloseArchive));
            Controls.Add(openCommands);
            Controls.Add(status);
            AddHistoryControls(modules);
            Controls.Add(body);
            body.Controls.Add(Ui.Row(Ui.Label("仅改名时填写新标题", 180), newTitle, Command("重新核对并改名", Rename)));
            body.Controls.Add(Ui.Row(history, profile));
            cleanup = Command("申请删除会话", RequestCleanup);
            cleanup.Enabled = false;
            body.Controls.Add(Ui.Row(Command("保存授权", () => Change(record => record.Service.Consent(record.Chat, history.Checked, profile.Checked))),
                Command("全部撤销", () => Change(record => record.Service.Consent(record.Chat, false, false))),
                Command("加密导出", Export), cleanup, Command("清理过期数据", Sweep)));
            body.Controls.Add(Ui.Label("授权保存在本机，撤销不会删除原记录。私人备注不用于回复。出机仍需另行审批。", 575));
            body.Controls.Add(coverage);
            body.Controls.Add(messages);
            body.Controls.Add(Ui.Row(Command("更正来源", () => Source(SourceState.Corrected)),
                Command("标记撤回", () => Source(SourceState.Recalled)), Command("删除来源", () => Source(SourceState.Deleted)),
                Command("核实缺口已补齐", VerifyCoverage)));
            body.Controls.Add(Ui.Label("记忆与画像  ·  选择一项查看依据，或选择上方历史消息新建。", 575));
            body.Controls.Add(items);
            quotes.Multiline = true;
            quotes.Height = 62;
            quotes.ReadOnly = true;
            quotes.ScrollBars = ScrollBars.Vertical;
            body.Controls.Add(quotes);
            foreach (MemoryKind value in Enum.GetValues(typeof(MemoryKind))) kind.Items.Add(MemoryBridge.Label(value));
            kind.SelectedIndex = (int)MemoryKind.Note;
            body.Controls.Add(Ui.Row(Ui.Label("类别", 70), kind, Ui.Label("主题", 70), topic));
            body.Controls.Add(Ui.Label("内容（更正来源时也使用此框）", 560));
            content.Multiline = true;
            content.Height = 60;
            body.Controls.Add(content);
            body.Controls.Add(Ui.Row(Command("新增记忆", Add, true), Command("确认选中项", () => Edit((record, item) =>
                record.Service.SetReview(record.Chat, item.Id, Review.Confirmed))), Command("固定更正", () => Edit((record, item) =>
                record.Service.Correct(record.Chat, item.Id, content.Text)))));
            body.Controls.Add(Ui.Row(Command("停用 / 启用", () => Edit((record, item) => record.Service.SetEnabled(record.Chat, item.Id, item.Disabled))),
                Command("事项已解决", () => Edit((record, item) => record.Service.Resolve(record.Chat, item.Id))),
                Command("遗忘此项", Forget)));
            items.SelectedIndexChanged += delegate { SelectItem(); };
            messages.SelectedIndexChanged += delegate
            {
                if (messages.SelectedIndex < 0) return;
                items.ClearSelected();
                quotes.Text = content.Text = view.Messages[messages.SelectedIndex].Text;
                topic.Clear();
            };
        }

        static ListBox List(string name)
        {
            return new ListBox { AccessibleName = name, Width = 552, Height = 108, HorizontalScrollbar = true };
        }

        static TextBox Field(string name, int width)
        {
            return new TextBox { AccessibleName = name, Width = width, MaxLength = 4096 };
        }

        Button Command(string name, Action action, bool primary = false)
        {
            var button = Ui.Button(name, primary);
            button.Click += delegate
            {
                if (scope.Stop.IsCancellationRequested || IsDisposed) return;
                try
                {
                    if (archivePlugin != null && !scope.CanAccess(archivePlugin)) throw new OperationCanceledException();
                    action();
                }
                catch (OperationCanceledException)
                {
                    if (IsDisposed) return;
                    CloseArchive();
                    status.Text = "访问已撤销，请核对清理票据。";
                }
                catch (Exception error)
                {
                    if (IsDisposed || scope.Stop.IsCancellationRequested) return;
                    if (error is InvalidOperationException) status.Text = error.Message;
                    else if (error is ArgumentException) status.Text = "请完整填写编号、标题或记忆内容。";
                    else status.Text = "无法完成本机操作，请核对文件权限、档案及剩余空间。";
                }
            };
            return button;
        }

        bool Ask(string text)
        {
            return MessageBox.Show(this, text, "记忆与画像", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes && !IsDisposed && !scope.Stop.IsCancellationRequested;
        }

        void Open(bool create)
        {
            if (create && !Ask("已核对插件编号、账号、对象唯一编号和会话标题？新档案默认不保存历史，不使用画像。")) return;
            string expected = String.IsNullOrWhiteSpace(title.Text) && !create ? null : Require.Text(title.Text.Trim());
            bridge.Manage(scope, plugin.Text.Trim(), expected, create, Reload);
        }

        void CloseArchive()
        {
            body.Visible = plugin.ReadOnly = title.ReadOnly = false;
            view = null;
            archivePlugin = null;
            historyTools.Visible = false;
            cleanup.Enabled = false;
            entries = null;
            messages.Items.Clear();
            items.Items.Clear();
            title.Clear(); newTitle.Clear(); topic.Clear(); content.Clear(); quotes.Clear();
            history.Checked = profile.Checked = false;
            coverage.Text = "";
            status.Text = "档案已关闭。";
        }

        void Reload(DesktopArchive record)
        {
            record.Check();
            view = record.Service.ReadHistory(record.Chat);
            entries = record.Service.ReadProfile(record.Chat);
            history.Checked = record.Service.Allowed(record.Chat, false);
            profile.Checked = record.Service.Allowed(record.Chat, true);
            archivePlugin = record.ArchivePlugin;
            RefreshHistoryControls();
            cleanup.Enabled = scope.RequestPrivacyCleanup != null && bridge.VerifyCleanup != null;
            title.Text = record.Chat.Title;
            plugin.ReadOnly = title.ReadOnly = body.Visible = true;
            messages.Items.Clear(); items.Items.Clear();
            topic.Clear(); content.Clear(); quotes.Clear();
            foreach (var row in view.Messages) messages.Items.Add(Describe(row));
            foreach (var entry in entries)
            {
                var item = entry.Item;
                string state = item.Disabled ? "已停用" : item.Resolved ? "已解决" : entry.Conflicting ? "有冲突" :
                    item.Review == Review.Locked ? "已固定" : item.Review == Review.Confirmed ? "已确认" : "待确认";
                items.Items.Add(state + " · " + MemoryBridge.Label(item.Kind) + " · " + item.Topic + "：" + item.Content);
            }
            coverage.Text = "历史 " + view.Messages.Length + " 条  ·  " + (view.From.HasValue ? Stamp(view.From) + " 至 " + Stamp(view.To) : "消息时间未知") +
                (view.HasGap ? "  ·  有缺口，暂停供应画像" : "  ·  未检测到缺口");
            status.Text = "本机档案已刷新。";
        }

        static string Stamp(DateTimeOffset? time) { return time.HasValue ? time.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "未知时间"; }
        static string Describe(Message row)
        {
            return Stamp(row.Time) + " · " + (row.Direction == Direction.Own ? "本人" : row.Speaker ?? "对方") + "：" + row.Text;
        }

        void SelectItem()
        {
            if (items.SelectedIndex < 0) return;
            messages.ClearSelected();
            var entry = entries[items.SelectedIndex];
            var item = entry.Item;
            kind.SelectedIndex = (int)item.Kind;
            topic.Text = item.Topic;
            content.Text = item.Content;
            quotes.Text = "核实：" + Stamp(item.Verified) + (item.Expires.HasValue ? "    到期：" + Stamp(item.Expires) : "    独立保存") +
                "\r\n" + String.Join("\r\n", entry.Quotes.Select(Describe));
        }

        void Change(Action<DesktopArchive> edit)
        {
            bridge.Manage(scope, archivePlugin, title.Text, false, record =>
            {
                if (!record.Service.IsCurrent(record.Chat, view.Revision))
                {
                    Reload(record);
                    throw new InvalidOperationException("档案已变化，请重新选择后操作。");
                }
                edit(record);
                if (record.Service.IsCurrent(record.Chat)) Reload(record);
                else CloseArchive();
            });
        }

        void Edit(Action<DesktopArchive, MemoryItem> edit)
        {
            if (items.SelectedIndex < 0) throw new InvalidOperationException("请先选择记忆项。");
            Change(record => edit(record, entries[items.SelectedIndex].Item));
        }

        Guid SelectedSource()
        {
            if (messages.SelectedIndex < 0) throw new InvalidOperationException("请先选择历史消息作为来源。");
            return view.Messages[messages.SelectedIndex].Id;
        }

        void Add()
        {
            var category = (MemoryKind)kind.SelectedIndex;
            var evidence = category == MemoryKind.Note ? null : new[] { SelectedSource() };
            Change(record => record.Service.Remember(record.Chat, category, topic.Text, content.Text, evidence));
        }

        void Source(SourceState state)
        {
            var id = SelectedSource();
            if (!Ask("确认修改选中的本地来源？依赖它的画像和事项将一并失效，不修改原聊天。")) return;
            Change(record =>
            {
                if (state == SourceState.Corrected) record.Service.CorrectSource(record.Chat, id, content.Text);
                else if (state == SourceState.Recalled) record.Service.Recall(record.Chat, id);
                else record.Service.DeleteSource(record.Chat, id);
            });
        }

        void Forget()
        {
            if (Ask("永久遗忘选中记忆？原历史消息将保留。")) Edit((record, item) => record.Service.Forget(record.Chat, item.Id));
        }

        void VerifyCoverage()
        {
            if (view.HasGap && Ask("是否已人工核对历史缺口？此操作不会自动补录。")) Change(record => record.Service.ConfirmCoverage(record.Chat));
        }

        void Rename()
        {
            string value = Require.Text(newTitle.Text.Trim());
            if (value == title.Text || !Ask("已核对账号和唯一编号，确认改名后仍为同一对象？历史保留，旧授权将撤销。")) return;
            Change(record => record.Service.RenameDesktop(record.Chat, value));
            title.Text = value;
            status.Text = "已改名并撤销授权。请重新打开档案，按需授权。";
        }

        void Sweep()
        {
            if (!Ask("清理当前会话的过期数据？独立备注另管。")) return;
            int updated = bridge.Sweep(scope, archivePlugin, title.Text);
            CloseArchive();
            status.Text = "已清理过期数据，更新 " + updated + " 个档案。";
        }

        void RequestCleanup()
        {
            var selected = view;
            if (selected == null || !bridge.RequestCleanup(scope, archivePlugin, selected.Revision,
                () => !IsDisposed && !Disposing && view == selected))
                status.Text = "无法复核当前档案或清理模块未接入，请重新打开。";
        }

        void Export()
        {
            using (var dialog = new SaveFileDialog { Filter = "本机加密备份|*.imhbackup", FileName = "会话备份.imhbackup", RestoreDirectory = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || IsDisposed || scope.Stop.IsCancellationRequested) return;
                var drive = new DriveInfo(Path.GetPathRoot(dialog.FileName));
                if (drive.DriveType != DriveType.Fixed) throw new InvalidOperationException("请选择本机固定磁盘。");
                Change(record =>
                {
                    var payload = record.Service.ExportEncrypted(record.Chat);
                    record.Check();
                    using (var file = File.Open(dialog.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        file.Write(payload, 0, payload.Length);
                });
                status.Text = "已导出 Windows 用户加密备份。删除档案不会删除此独立副本。";
            }
        }

    }
}
#endif
