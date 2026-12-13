#if IMHELPER_APP
using System;
using System.Threading;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Memory
{
    internal sealed partial class MemoryPanel
    {
        DesktopModules host;
        FlowLayoutPanel openCommands, historyTools;
        readonly CheckBox dates = new CheckBox { Text = "按日期", AutoSize = true };
        readonly NumericUpDown recent = new NumericUpDown { Minimum = 1, Maximum = 5000, Value = 50, Width = 80 };
        readonly DateTimePicker from = DateField(-7), to = DateField(0);
        readonly Label historyHint = Ui.Label("", 550);
        readonly Button start = Ui.Button("读取更多历史", true), stop = Ui.Button("停止补录");
        CancellationTokenSource running;

        static DateTimePicker DateField(int offset)
        {
            return new DateTimePicker { Value = DateTime.Today.AddDays(offset), Format = DateTimePickerFormat.Short,
                Width = 128, MaxDate = DateTime.Today };
        }

        void AddHistoryControls(DesktopModules modules)
        {
            host = modules;
            historyTools = new FlowLayoutPanel { AutoSize = true, Visible = false, WrapContents = false,
                FlowDirection = FlowDirection.TopDown };
            historyTools.Controls.Add(Ui.Row(Ui.Label("最近条数", 90), recent, dates, from, Ui.Label("至", 30), to));
            historyTools.Controls.Add(Ui.Row(start, stop));
            historyTools.Controls.Add(historyHint);
            Controls.Add(historyTools);
            from.Enabled = to.Enabled = stop.Enabled = false;
            dates.CheckedChanged += delegate { from.Enabled = to.Enabled = dates.Checked; recent.Enabled = !dates.Checked; };
            start.Click += delegate { StartHistory(); };
            stop.Click += delegate { if (running != null) running.Cancel(); };
        }

        void RefreshHistoryControls()
        {
            historyTools.Visible = true;
            IHistorySource source;
            bool available = host.HistorySources.TryGetValue(archivePlugin, out source) && source != null;
            start.Enabled = available && history.Checked && scope.CanAccess(archivePlugin) && running == null;
            historyHint.Text = !available ? "此插件未接入可核验的历史来源，不能补录。" : !history.Checked ?
                "先勾选保存历史并保存授权。" : "点击后先核验并预览窗口；仅保留最近 30 天内可见的消息。";
        }

        async void StartHistory()
        {
            if (running != null || view == null || archivePlugin == null) return;
            var selected = view;
            string owner = archivePlugin, expected = title.Text;
            try
            {
                IHistorySource source;
                if (!scope.CanAccess(owner) || !host.HistorySources.TryGetValue(owner, out source) || source == null) return;
                if (dates.Checked && from.Value.Date > to.Value.Date) { status.Text = "起始日期不能晚于结束日期。"; return; }
                var range = dates.Checked ? new HistoryRange(from.Value.Date, to.Value.Date.AddDays(1)) : new HistoryRange((int)recent.Value);
                var target = source.Preview(scope);
                if (target == null || !target.Valid(scope, owner, expected))
                {
                    start.Enabled = false;
                    historyHint.Text = "目标、标题或历史权限无法核实。请核对插件授权并重新打开档案。";
                    return;
                }
                string preview = String.Format("插件：{0}\n账号：{1}\n{2}：{3}（{4}）\n窗口：0x{5:X}  绑定：{6}\n范围：{7}\n" +
                    "将暂停该窗托管并逐页读取。用户接手即停止，不能保证恢复原位置。是否继续？",
                    owner, scope.Account, scope.Group ? "群聊" : "联系人", expected, scope.Contact,
                    target.Window.ToInt64(), target.Title.Identity.Binding, range.Description);
                if (!Ask(preview) || view != selected || !scope.CanAccess(owner) || !target.Valid(scope, owner, expected)) return;
                running = new CancellationTokenSource();
                body.Enabled = openCommands.Enabled = historyTools.Controls[0].Enabled = start.Enabled = false;
                stop.Enabled = true;
                status.Text = "正在补录；点击停止或接手窗口即可让出。";
                var run = new HistoryRun(bridge, scope, owner, expected, selected.Revision, source, target, host.Gate);
                var report = await run.RunAsync(range, running.Token);
                if (IsDisposed || scope.Stop.IsCancellationRequested) return;
                if (!scope.CanAccess(owner)) { CloseArchive(); return; }
                bridge.Manage(scope, owner, expected, false, Reload);
                status.Text = DescribeReport(report);
            }
            catch (Exception)
            {
                if (!IsDisposed && !scope.Stop.IsCancellationRequested)
                {
                    CloseArchive();
                    status.Text = "补录中断，请重新核对窗口、授权与已保存的覆盖范围。";
                }
            }
            finally
            {
                if (running != null)
                {
                    running.Dispose(); running = null;
                    if (!IsDisposed && !scope.Stop.IsCancellationRequested)
                    {
                        body.Enabled = openCommands.Enabled = historyTools.Controls[0].Enabled = true;
                        stop.Enabled = false;
                        if (archivePlugin != null) RefreshHistoryControls();
                    }
                }
            }
        }

        static string DescribeReport(HistoryReport report)
        {
            string reason;
            switch (report.Reason)
            {
                case HistoryStop.Boundary: reason = "到达来源边界"; break;
                case HistoryStop.Range: reason = "已读到所选范围"; break;
                case HistoryStop.Unchanged: reason = "连续两页没有新增"; break;
                case HistoryStop.Gap: reason = "来源存在缺口，已停止"; break;
                case HistoryStop.Cancelled: reason = "已取消或让出窗口"; break;
                case HistoryStop.Busy: return "桌面正忙，未开始补录。";
                case HistoryStop.Denied: return "未能确认目标、暂停托管或取得历史授权，未开始补录。";
                case HistoryStop.Limit: reason = "已达单次 100 页上限"; break;
                default: reason = "读取中断"; break;
            }
            return reason + " · 已读 " + report.Pages + " 页，新增 " + report.Added + " 条" +
                (report.Gap ? " · 有缺口" : "") + (report.Restored ? " · 已恢复原位置" : " · 未确认恢复原位置");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && running != null) running.Cancel();
            base.Dispose(disposing);
        }
    }
}
#endif
