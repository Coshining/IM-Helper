#if IMHELPER_APP
using System;
using System.Drawing;
using System.Windows.Forms;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed class DecisionPanel : FlowLayoutPanel
    {
        private readonly DesktopAdapter adapter;
        private readonly DesktopScope scope;
        private readonly ComboBox list = new ComboBox { Width = 480, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox details = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
            Width = 550, Height = 190, AccessibleName = "审批详情" };
        private readonly Label summary = new Label { AutoSize = true, ForeColor = Color.FromArgb(0, 108, 86) };
        private Pending[] items;

        internal DecisionPanel(DesktopAdapter adapter, DesktopScope scope)
        {
            this.adapter = adapter; this.scope = scope;
            adapter.Open(scope);
            AutoScroll = true; Padding = new Padding(18); WrapContents = false;
            FlowDirection = FlowDirection.TopDown;
            Controls.Add(summary); Controls.Add(list); Controls.Add(details);
            var buttons = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(560, 0) };
            Add(buttons, "刷新", RefreshItems);
            Add(buttons, "暂不处理", () => Decide(Choice.Defer));
            Add(buttons, "拒绝并接管", () => Decide(Choice.RejectAndTakeOver));
            Add(buttons, "本人已回复", () => Decide(Choice.AlreadyHandled));
            Controls.Add(buttons);
            Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(540, 0), Text =
                "仅显示当前账号与会话。请返回已核验的会话，预览对象和最终正文后逐条批准。此页不会发送。\n托管只处理授权范围内的新来信，5 秒内可接管；重大事项立即暂停。" });
            list.SelectedIndexChanged += delegate { SelectItem(); };
            adapter.Cleared += ClearView;
            Disposed += delegate { adapter.Cleared -= ClearView; };
            RefreshItems();
        }

        private void ClearView()
        {
            if (IsDisposed) return;
            items = new Pending[0]; list.Items.Clear(); details.Clear();
            summary.Text = "已撤销访问"; Enabled = false;
        }

        private static void Add(Control row, string text, Action action)
        {
            var button = new Button { AutoSize = true, Text = text, MinimumSize = new Size(88, 34) };
            button.Click += delegate { action(); };
            row.Controls.Add(button);
        }

        private void RefreshItems()
        {
            if (IsDisposed || scope.Stop.IsCancellationRequested || !adapter.Accessible) return;
            list.Items.Clear();
            items = adapter.Items();
            summary.Text = String.Format("待本人处理 {0} 项    ·    托管 {1} 个会话", items.Length, adapter.Managed);
            foreach (var item in items) list.Items.Add(item.Target.Chat + "   ·   " + item.Reason);
            if (items.Length == 0) details.Text = "暂无待办";
            else list.SelectedIndex = 0;
        }

        private void SelectItem()
        {
            if (list.SelectedIndex < 0 || scope.Stop.IsCancellationRequested || !adapter.Accessible) return;
            var item = items[list.SelectedIndex];
            details.Text = String.Format("对象：{0}  {1}\r\n最新原句：{2}\r\n原因：{3}\r\n依据：{4}\r\n缺失：{5}\r\n建议：{6}\r\n可能承诺：{7}",
                item.Target.Chat, item.Target.Speaker, item.Trigger, item.Reason, item.Evidence, item.Missing, item.Suggested, item.Commitment);
            details.Text += String.Format("\r\n需决定：{0}\r\n首次原句：{1}\r\n创建：{2:g}  更新：{3:g}\r\n首次轮次：{4}  上轮：{5}  当前轮：{6}\r\n批准范围：{7}",
                item.Question, item.InitialTrigger, item.CreatedUtc.ToLocalTime(), item.UpdatedUtc.ToLocalTime(),
                item.InitialRound, item.PreviousRound == 0 ? "无" : item.PreviousRound.ToString(), item.Target.Round, item.ApprovalScope);
        }

        private void Decide(Choice choice)
        {
            if (list.SelectedIndex < 0 || scope.Stop.IsCancellationRequested || !adapter.Accessible) return;
            bool applied = adapter.Resolve(items[list.SelectedIndex], choice);
            RefreshItems();
            if (!applied) summary.Text = "事项已更新，请重新核对";
        }
    }
}
#endif
