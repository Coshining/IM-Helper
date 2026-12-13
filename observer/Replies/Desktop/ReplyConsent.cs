#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Replies
{
    internal sealed class ReplyConsent : Form
    {
        internal readonly CheckBox Allow = new CheckBox { AutoSize = true,
            Text = "我已核对脱敏内容和费用，允许仅本次联网生成（不向聊天对象发送）" };
        internal readonly Button Submit = Ui.Button("允许本次生成", true);
        internal readonly TextBox Request = new TextBox { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Vertical, BackColor = Color.White, AccessibleName = "本次将发送的完整请求" };
        private readonly TaskCompletionSource<bool> answer = new TaskCompletionSource<bool>();
        private readonly CancellationToken stop;
        private bool approved;

        internal ReplyConsent(ReplyPreview plan, CancellationToken stop, string managedScope = null)
        {
            this.stop = stop;
            Text = "出机预览  ·  仅限本次云端建议";
            Font = new Font("Microsoft YaHei UI", 10);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            ClientSize = new Size(690, 630);
            MinimumSize = new Size(530, 450);
            Padding = new Padding(18);
            var settings = plan.Settings;
            var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(0, 245),
                AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var summary = Ui.Label(settings.Provider + "  /  " + settings.Region + "  /  " + settings.Model + "\n" +
                settings.Endpoint + "\n保留说明：" + settings.Retention + "\n数据：" + Categories(plan.Data) +
                "\n估计输入 " + plan.EstimatedInputTokens + "，最多输出 " + settings.MaxOutputTokens +
                " Token；本次预计预留 " + Yuan(plan.EstimatedYuan) + "\n" + Budget(settings, plan.Usage), 620);
            header.Controls.Add(summary);
            header.Resize += delegate { summary.MaximumSize = new Size(Math.Max(320, header.ClientSize.Width - 32), 0); };
            Request.Text = plan.Payload;
            var cancel = Ui.Button("取消");
            FlowLayoutPanel panel = null;
            if (managedScope != null)
            {
                Text = "托管专用联网授权  ·  仅此私聊";
                ClientSize = new Size(740, 690);
                Allow.Text = "我已核对范围、接收方和费用，单独授权托管联网生成。接管或暂停可撤销。";
                Submit.Text = "授权托管生成 30 分钟";
                var scope = Ui.Label(managedScope, 650);
                scope.ForeColor = Ui.Green;
                panel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
                    MaximumSize = new Size(0, 160), AutoScroll = true };
                panel.Controls.Add(scope);
                panel.Resize += delegate { scope.MaximumSize = new Size(Math.Max(300, panel.Width - 36), 0); };
            }
            CancelButton = cancel;
            cancel.Click += delegate { Close(); };
            Submit.Enabled = false;
            Allow.CheckedChanged += delegate { Submit.Enabled = Allow.Checked && !stop.IsCancellationRequested; };
            Submit.Click += delegate { approved = Allow.Checked && !stop.IsCancellationRequested; Close(); };
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
            footer.Controls.AddRange(new Control[] { Allow, Ui.Row(cancel, Submit) });
            footer.Resize += delegate { Allow.MaximumSize = new Size(Math.Max(300, footer.Width - 12), 0); };
            Controls.Add(Request); Controls.Add(header); Controls.Add(footer);
            if (panel != null) Controls.Add(panel);
        }

        private static string Categories(ReplyData data)
        {
            var names = new List<string> { "近期消息" };
            if (data.HasFlag(ReplyData.Profile)) names.Add("画像");
            if (data.HasFlag(ReplyData.Evidence)) names.Add("证据片段");
            if (data.HasFlag(ReplyData.Skill)) names.Add("对话策略");
            if (data.HasFlag(ReplyData.Style)) names.Add("风格与语气");
            return string.Join("、", names);
        }

        internal static string Yuan(decimal? value)
        {
            return value.HasValue ? value.Value.ToString("0.00##########") + " 元" : "未设";
        }

        internal static string Budget(ReplySettings settings, ReplyUsage usage)
        {
            string day = settings == null ? "" : "，上限 " + Yuan(settings.DailyLimitYuan);
            string month = settings == null ? "" : "，上限 " + Yuan(settings.MonthlyLimitYuan);
            return "今日估算 " + Yuan(usage.DailyYuan) + "，待核预留 " + Yuan(usage.DailyReservedYuan) + day +
                "\n本月估算 " + Yuan(usage.MonthlyYuan) + "，待核预留 " + Yuan(usage.MonthlyReservedYuan) + month +
                "\n本月服务商回报用量（Token）：输入 " + usage.MonthlyInputTokens + "，输出 " + usage.MonthlyOutputTokens +
                "\n账单未核销：金额按所填单价估算，不是服务商实际扣费。";
        }

        internal static async Task<bool> AskAsync(IWin32Window owner, ReplyPreview plan, CancellationToken stop)
        {
            return await AskAsync(owner, plan, stop, null);
        }

        internal static async Task<bool> AskAsync(IWin32Window owner, ReplyPreview plan, CancellationToken stop, string managedScope)
        {
            if (stop.IsCancellationRequested || plan.Status != ReplyStatus.Ready || owner == null) return false;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, plan.Revoked))
            using (var dialog = new ReplyConsent(plan, linked.Token, managedScope))
            {
                if (linked.IsCancellationRequested) return false;
                dialog.Show(owner);
                using (linked.Token.Register(dialog.CancelPreview))
                    return await dialog.answer.Task && !linked.IsCancellationRequested;
            }
        }

        private void CancelPreview()
        {
            try { BeginInvoke(new Action(Close)); }
            catch (InvalidOperationException) { }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) answer.TrySetResult(approved && !stop.IsCancellationRequested);
        }
    }
}
#endif
