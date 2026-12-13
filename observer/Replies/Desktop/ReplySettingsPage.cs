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
        private readonly Label status = Ui.Label("保存仅写入本机。生成建议时仍需逐次核对出机预览。", 580);
        private readonly Button trial = Ui.Button("虚构样例试连");
        private readonly CancellationTokenSource lifetime;
        private ReplySettings loaded;

        internal ReplySettingsPage(DesktopScope scope, ReplyStore store)
        {
            this.scope = scope;
            this.store = store;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop);
            AutoScroll = true;
            WrapContents = false;
            FlowDirection = FlowDirection.TopDown;
            Padding = new Padding(18);
            var read = Ui.Button("读取配置与用量");
            var save = Ui.Button("加密保存", true);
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
                Ui.Row(save, trial), status,
                Ui.Label("按服务商用量和所填单价估算。超时或无用量时保留预估费用。本机限额不替代云端账单。", 580) });
            Enabled = Active;
        }

        private bool Active { get { return !IsDisposed && !Disposing && !scope.Synthetic && !lifetime.IsCancellationRequested; } }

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
            ApiKey.Clear();
            try
            {
                var state = store.Read();
                loaded = state.Settings;
                if (loaded == null) { status.Text = "当前账号尚未配置，请填写后保存。"; return false; }
                provider.Text = loaded.Provider; region.Text = loaded.Region; model.Text = loaded.Model;
                endpoint.Text = loaded.Endpoint; retention.Text = loaded.Retention;
                input.Text = loaded.InputYuanPerMillion.ToString(CultureInfo.InvariantCulture);
                output.Text = loaded.OutputYuanPerMillion.ToString(CultureInfo.InvariantCulture);
                daily.Text = Convert.ToString(loaded.DailyLimitYuan, CultureInfo.InvariantCulture);
                monthly.Text = Convert.ToString(loaded.MonthlyLimitYuan, CultureInfo.InvariantCulture);
                var usage = ReplyUsage.Current(state);
                budget.Text = ReplyConsent.Budget(loaded, usage) + "\n本月 Token：输入 " + usage.MonthlyInputTokens +
                    "，输出 " + usage.MonthlyOutputTokens;
                status.Text = "已读取本机配置，密钥不回显。";
                return true;
            }
            catch (Exception) { status.Text = "无法读取本机配置，请核对 Windows 用户和文件权限。"; return false; }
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
                if (!LoadSaved()) return false;
                status.Text = "已按当前 Windows 用户加密保存。试连只使用已保存的设置，可能计费。";
                return true;
            }
            catch (FormatException) { status.Text = "请使用非负数字和小数点填写单价、限额。"; }
            catch (ArgumentException) { status.Text = "请核对服务信息、HTTPS 地址、密钥、正数单价及至少一个限额。"; }
            catch (Exception) { status.Text = "保存失败，请检查本机存储。"; }
            finally { ApiKey.Clear(); }
            return false;
        }

        private async void RunTrial(object sender, EventArgs args)
        {
            if (!Active || !trial.Enabled) return;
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
                    if (Active) status.Text = "已取消试连，未发出请求。";
                    return;
                }
                if (!Active) return;
                status.Text = "正在使用已保存的配置测试虚构样例…";
                var result = await service.GenerateAsync(plan, plan.Data, () => !stop.IsCancellationRequested, stop);
                if (!Active) return;
                var shown = ReplyDisplay.Show(result);
                status.Text = shown.First.Length == 0 ? shown.Risk : "试连成功：" + shown.First + "\n" + shown.Basis;
            }
            catch (Exception) { if (Active) status.Text = "试连失败，请检查配置和本机授权。"; }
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
