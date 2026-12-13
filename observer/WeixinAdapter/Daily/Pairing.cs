#if IMHELPER_APP
using System;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.WeixinDevice
{
    internal sealed class Pairing : FlowLayoutPanel
    {
        private readonly PreviewSession session;
        private readonly CheckBox consent = new CheckBox { AutoSize = true, Text = "我已核对账号及聊天对象，仅允许本次临时配对" };
        private readonly Button begin = new Button { AutoSize = true, Text = "选择已打开的独立聊天窗", Enabled = false };
        private readonly Button stop = new Button { AutoSize = true, Text = "撤销本次配对" };
        private readonly Label status = DevicePage.TextLine("未配对，不读取聊天。");
        private readonly Timer timer = new Timer { Interval = 200 };
        private WindowPicker picker;
        private WindowCandidate candidate;
        private Selection selected;

        internal Pairing(PreviewSession session)
        {
            this.session = session;
            AutoSize = true; FlowDirection = FlowDirection.TopDown; WrapContents = false;
            Controls.AddRange(new Control[] {
                DevicePage.TextLine("仅限普通独立聊天窗。允许核对前台、遮挡和窗口标题，用 UIA 读取末条完整可见文字。不会截图、翻页、入库、上传或发送。"),
                DevicePage.TextLine("勾选后点击选择，在目标窗按 Ctrl + Alt + F8，再保持同一窗口前台按 Ctrl + Alt + F9 确认。每步限 15 秒。"),
                consent, begin, stop, status });
            consent.CheckedChanged += delegate { begin.Enabled = consent.Checked && session.Available; };
            begin.Click += delegate { Guard(Start); };
            stop.Click += delegate { End("已撤销。重新配对请暂停并重新启用日常模式。"); };
            timer.Tick += delegate { Guard(Poll); };
        }

        private void Guard(Action action)
        {
            try
            {
                if (!session.Available || !consent.Checked || (candidate != null && !candidate.Valid))
                    End("失焦或授权中断，配对已撤销。");
                else action();
            }
            catch (Exception) { End("无法核验目标，配对已撤销。"); }
        }

        private void Start()
        {
            begin.Enabled = consent.Enabled = false;
            picker = new WindowPicker(Handle);
            if (!picker.Arm(handle => Guard(() => Freeze(handle)))) { End("选窗快捷键不可用。"); return; }
            timer.Start(); status.Text = "等待在已打开的目标窗按 Ctrl + Alt + F8。";
        }

        private void Freeze(IntPtr handle)
        {
            if (handle == IntPtr.Zero) { End("选窗超时。"); return; }
            candidate = new WindowCandidate(handle);
            if (!candidate.Valid || !picker.Arm(window => Guard(() => Confirm(window)), handle))
            { End("选窗失效或确认键不可用。"); return; }
            status.Text = "请保持原窗口前台，按 Ctrl + Alt + F9 确认。";
        }

        private void Confirm(IntPtr window)
        {
            Desktop.PollWindowEvents();
            selected = candidate.Confirm(window, Selection.Capture);
            var proof = selected == null ? null : selected.Proof;
            if (proof == null || !session.Available || !proof.Valid()) { End("版本不符、已失焦或窗口重建。"); return; }
            var seed = new Target(proof.Handle, proof.Pid, Kind.Unknown, null, proof.ProcessStart, proof.ThreadId);
            var target = new Weixin(seed, false).Resolve();
            if (!session.Available || !proof.Valid() || target == null || target.Kind != Kind.Chat || target.IsAssistant ||
                target.Pid != proof.Pid || target.Handle != proof.Handle || target.ProcessStart != proof.ProcessStart ||
                target.ThreadId != proof.ThreadId || String.IsNullOrWhiteSpace(target.Caption))
            { End("仅限可辨认的普通独立聊天窗，主窗和文件传输助手不可配对。"); return; }
            var grant = new DailyGrant(target, proof.Generation, proof.Lost,
                (item, generation) => item == target && generation == proof.Generation && candidate.Valid && proof.Valid(),
                () => consent.Checked && session.Available, () => false);
            session.Attach(grant);
            status.Text = session.Status;
        }

        private void Poll()
        {
            picker.Expire();
            if (selected == null) return;
            if (!selected.Valid) End("配对已失效，未继续观察。");
            else status.Text = session.Status;
        }

        private void End(string message)
        {
            timer.Stop();
            session.Revoke();
            if (picker != null) picker.Dispose();
            if (candidate != null) candidate.Dispose();
            selected = null; picker = null; candidate = null;
            begin.Enabled = stop.Enabled = consent.Enabled = false;
            status.Text = message;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) { End("已关闭"); timer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
#endif
