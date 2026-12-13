#if IMHELPER_APP
using System;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Replies
{
    internal sealed class ReplySettingsPage : FlowLayoutPanel
    {
        private readonly DesktopScope scope;
        private readonly ReplyStore store;
        private readonly TextBox provider = new TextBox(), region = new TextBox(), endpoint = new TextBox();
        private readonly TextBox model = new TextBox(), retention = new TextBox();
        private readonly TextBox input = new TextBox(), output = new TextBox(), daily = new TextBox(), monthly = new TextBox();
        internal readonly TextBox ApiKey = new TextBox { UseSystemPasswordChar = true, MaxLength = 4096 };
        private readonly Label budget = Ui.Label("尚未读取本机配置。", 580);
        internal string BudgetText { get { return budget.Text; } }
        private readonly Label status = Ui.Label("保存仅写入本机。生成建议时仍需逐次核对出机预览。", 580);
        private readonly Button trial = Ui.Button("虚构样例试连");
        private readonly CancellationTokenSource lifetime;
        private readonly Action<DesktopScope> invalidate;
        private ReplySettings loaded;
        private int operation;

        internal ReplySettingsPage(DesktopScope scope, ReplyStore store)
            : this(scope, store, null) { }

        internal ReplySettingsPage(DesktopScope scope, ReplyStore store, Action<DesktopScope> invalidate)
        {
            this.invalidate = invalidate;
            this.scope = scope;
            this.store = store;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop);
            AutoScroll = true;
            WrapContents = false;
            FlowDirection = FlowDirection.TopDown;
            Padding = new Padding(18);
            var read = Ui.Button("读取配置与用量");
            var save = Ui.Button("加密保存", true);
            var clear = Ui.Button("撤销并清除云配置");
            clear.Click += delegate {
                if (!Active) return;
                var answer = MessageBox.Show(this, "确认撤销账号「" + scope.Account + "」所有会话的云建议连接？\n" +
                    "将取消在途生成，删除本机模型配置和密钥，保留费用账本。\n已提交的请求仍可能计费。服务商端密钥需另行吊销。",
                    "撤销并清除云配置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer == DialogResult.Yes) ClearSettings();
            };
            read.Click += delegate { LoadSaved(); };
            save.Click += delegate { SaveSettings(); };
            trial.Click += RunTrial;
            var title = Ui.Label("云端建议  /  本账号生成费用", 580);
            title.ForeColor = Ui.Green;
            Controls.AddRange(new Control[] { Ui.Row(title, read), budget,
                Ui.Label("仅连接信任的 HTTPS 服务。填写兼容模式的基础地址（含版本）或完整 chat/completions 地址。", 580),
                Row("服务商", provider, "地域", region), Row("接口地址", endpoint),
                Row("模型版本", model), Row("数据保留说明", retention), Row("访问密钥", ApiKey),
                Ui.Label("每次保存需重新输入密钥。单价单位：元 / 百万 Token。限额至少填一项，填 0 停止新请求。", 580),
                Row("输入单价", input, "输出单价", output), Row("日限额（元）", daily, "月限额（元）", monthly),
                Ui.Row(save, trial, clear), status,
                Ui.Label("待核预留包括在途、超时或未收到用量的请求，不计入已回报的 Token 数。本机限额不能限制云端实际扣费。", 580) });
            Enabled = Active;
        }

        private bool Active { get { return !IsDisposed && !Disposing && !scope.Synthetic && !lifetime.IsCancellationRequested; } }

        private void ResetFields()
        {
            loaded = null;
            foreach (var field in new[] { ApiKey, provider, region, endpoint, model, retention, input, output, daily, monthly })
            {
                field.Clear();
                field.ClearUndo();
            }
        }

        internal bool ClearSettings()
        {
            if (!Active) return false;
            operation++;
            ResetFields();
            try
            {
                store.ClearConfiguration();
            }
            catch (Exception)
            {
                status.Text = "未能确认清除成功，请暂停使用并检查本机文件权限后重试。费用账本未主动删除。";
                return false;
            }
            try
            {
                if (invalidate != null) invalidate(scope);
                budget.Text = ReplyConsent.Budget(null, store.Usage);
                status.Text = "已撤销本账号云建议连接，清除本机配置和密钥，保留费用账本。服务商端密钥需另行吊销。";
                return true;
            }
            catch (Exception)
            {
                status.Text = "本机配置和密钥已清除，界面刷新失败。请全部暂停后重新启用。";
                return false;
            }
        }

        private static Control Row(string name, TextBox field, string other = null, TextBox second = null)
        {
            var label = Ui.Label(name, 104);
            label.MinimumSize = new Size(104, 0);
            field.AccessibleName = name;
            field.Width = second == null ? 438 : 160;
            if (second == null) return Ui.Row(label, field);
            var next = Ui.Label(other, 104);
            next.MinimumSize = label.MinimumSize;
            second.AccessibleName = other;
            second.Width = field.Width;
            return Ui.Row(label, field, next, second);
        }

        internal bool LoadSaved()
        {
            if (!Active) return false;
            ResetFields();
            try
            {
                var state = store.Read();
                loaded = state.Settings;
                budget.Text = ReplyConsent.Budget(loaded, ReplyUsage.Current(state));
                if (loaded == null) { status.Text = "当前账号尚未配置，请填写后保存。"; return false; }
                provider.Text = loaded.Provider; region.Text = loaded.Region; model.Text = loaded.Model;
                endpoint.Text = loaded.Endpoint; retention.Text = loaded.Retention;
                input.Text = loaded.InputYuanPerMillion.ToString(CultureInfo.InvariantCulture);
                output.Text = loaded.OutputYuanPerMillion.ToString(CultureInfo.InvariantCulture);
                daily.Text = Convert.ToString(loaded.DailyLimitYuan, CultureInfo.InvariantCulture);
                monthly.Text = Convert.ToString(loaded.MonthlyLimitYuan, CultureInfo.InvariantCulture);
                status.Text = "已读取本机配置，密钥不回显。";
                return true;
            }
            catch (Exception) { budget.Text = "费用账本未能读取。"; status.Text = "无法读取本机配置，请核对 Windows 用户和文件权限。"; return false; }
        }

        private static decimal? Amount(TextBox field)
        {
            string value = field.Text.Trim();
            if (value.Length == 0) return null;
            decimal amount;
            if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
                throw new FormatException();
            return amount;
        }

        internal bool SaveSettings()
        {
            if (!Active) return false;
            try
            {
                var settings = new ReplySettings {
                    Provider = provider.Text.Trim(), Region = region.Text.Trim(), Endpoint = endpoint.Text.Trim(),
                    Model = model.Text.Trim(), Retention = retention.Text.Trim(), DailyLimitYuan = Amount(daily),
                    MonthlyLimitYuan = Amount(monthly), InputYuanPerMillion = Amount(input) ?? 0,
                    OutputYuanPerMillion = Amount(output) ?? 0
                };
                if (loaded != null)
                {
                    settings.MaxOutputTokens = loaded.MaxOutputTokens;
                    settings.TimeoutMilliseconds = loaded.TimeoutMilliseconds;
                }
                store.Configure(settings, ApiKey.Text);
                operation++;
                if (!LoadSaved()) return false;
                status.Text = "已按当前 Windows 用户加密保存。试连只使用已保存的设置，可能计费。";
                return true;
            }
            catch (FormatException) { status.Text = "请使用非负数字和小数点填写单价、限额。"; }
            catch (ArgumentException) { status.Text = "请核对服务信息、HTTPS 地址、密钥、正数单价及至少一个限额。"; }
            catch (Exception) { status.Text = "保存失败，请检查本机存储。"; }
            finally { ApiKey.Clear(); ApiKey.ClearUndo(); }
            return false;
        }

        private async void RunTrial(object sender, EventArgs args)
        {
            if (!Active || !trial.Enabled) return;
            int current = ++operation;
            trial.Enabled = false;
            try
            {
                var context = new ReplyContext { Messages = new[] { new ReplyMessage(true, "你好，周末营业吗？") },
                    Evidence = new[] { new ReplyEvidence("虚构门店", "演示版", "营业时间", "周六上午十点至下午五点营业。") } };
                var service = new CloudReplyService(store);
                var plan = service.Preview(context);
                if (plan.Status != ReplyStatus.Ready) { status.Text = ReplyDisplay.Reason(plan.Status); return; }
                var stop = lifetime.Token;
                if (!await ReplyConsent.AskAsync(FindForm(), plan, stop))
                {
                    if (Active && current == operation) status.Text = "已取消试连，未发出请求。";
                    return;
                }
                if (!Active || current != operation || plan.Revoked.IsCancellationRequested) return;
                status.Text = "正在使用已保存的配置测试虚构样例…";
                var result = await service.GenerateAsync(plan, plan.Data, () => !stop.IsCancellationRequested, stop);
                if (!Active || current != operation) return;
                if (plan.Revoked.IsCancellationRequested) { status.Text = "连接已变化，试连结果已丢弃。"; return; }
                var shown = ReplyDisplay.Show(result);
                status.Text = shown.First.Length == 0 ? shown.Risk : "试连成功：" + shown.First + "\n" + shown.Basis;
                try { budget.Text = ReplyConsent.Budget(plan.Settings, store.Usage); }
                catch (Exception) { budget.Text = "费用账本未能刷新，请重新读取。"; }
            }
            catch (Exception) { if (Active && current == operation) status.Text = "试连失败，请检查配置和本机授权。"; }
            finally { if (Active) trial.Enabled = true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) { lifetime.Cancel(); lifetime.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
#endif
