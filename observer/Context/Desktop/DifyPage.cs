#if IMHELPER_APP
using System;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Context
{
    internal sealed class DifyPage : ContextPage
    {
        readonly Dify connector;
        readonly TextBox endpoint = Field("服务地址", 325), dataset = Field("知识库 ID", 265), key = Field("访问凭据", 260),
            region = Field("地域", 110), retention = Field("保留说明", 300), query = Field("授权短句", 290),
            results = Area("外部原句", 150);
        readonly NumericUpDown cost = Money(), limit = Money();

        static NumericUpDown Money()
        {
            return new NumericUpDown { DecimalPlaces = 4, Increment = 0.01m, Maximum = 100000, Width = 115 };
        }

        internal DifyPage(DesktopScope scope, Dify connector) : base(scope)
        {
            this.connector = connector;
            key.UseSystemPasswordChar = true;
            Row(Label("HTTPS 服务地址（含 /v1）"), endpoint);
            Row(Label("知识库 ID"), dataset, Label("地域"), region);
            Row(Label("访问凭据"), key);
            Row(Label("保留说明"), retention);
            Row(Label("单次预估 ¥"), cost, Label("本账号日限额 ¥"), limit);
            Row(Command("加密保存", Save), Command("移除此连接", Remove));
            Row(Label("短句"), query, Command("测试已保存连接", Retrieve, true));
            Row(results);
            Reload();
        }

        void Reload()
        {
            var saved = connector.Settings();
            endpoint.Text = saved == null ? "" : saved.Endpoint;
            dataset.Text = saved == null ? "" : saved.Dataset;
            region.Text = saved == null ? "" : saved.Region;
            retention.Text = saved == null ? "" : saved.Retention;
            cost.Value = saved == null ? 0 : saved.Estimate;
            limit.Value = saved == null ? 0 : saved.DailyLimit;
            key.Clear(); results.Clear();
            Status.Text = saved == null ? "未连接" : "已保存配置，修改时需重新填写凭据。";
        }

        void Save()
        {
            if (cost.Value == 0 && !Confirm("确认服务免费？单次预估为零时不会累计费用。")) return;
            connector.Save(new DifySettings(endpoint.Text, dataset.Text, region.Text, retention.Text, key.Text, cost.Value, limit.Value));
            Reload();
        }

        void Remove()
        {
            if (Confirm("删除本会话连接和本机凭据？")) { connector.Remove(); Reload(); }
        }

        async void Retrieve()
        {
            Lifetime.Begin();
            try
            {
                results.Clear(); Status.Text = "等待授权或检索结果…";
                Enabled = false;
                var findings = await connector.RetrieveAsync(query.Text, Confirm, Stop);
                if (Stop.IsCancellationRequested) return;
                results.Text = findings.ToString(); Status.Text = "检索完成 · 仅供本机查看";
            }
            catch (Exception error) { Report(error); }
            finally { Lifetime.End(); if (!Stop.IsCancellationRequested) Enabled = true; }
        }
    }
}
#endif
