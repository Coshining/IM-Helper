using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.WeixinDevice;
using Microsoft.Win32;

internal sealed class RootOnly : Form
{
    private readonly CheckBox consent = new CheckBox { AutoSize = true,
        Text = "仅核对我选定的文件传输助手独立窗的进程及非文本根属性" };
    private readonly Button begin = new Button { AutoSize = true, Text = "开始选窗", Enabled = false };
    private readonly Button cancel = new Button { AutoSize = true, Text = "取消", Enabled = false };
    private readonly Label status = new Label { AutoSize = true, Text = "未检查", ForeColor = Color.Teal };
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
    private WindowPicker picker;
    private WindowCandidate candidate;
    private CancellationTokenSource attempt;
    private volatile bool interrupted;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1 || args[0] != "ManualRootOnly") return 2;
        Desktop.SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        try
        {
            using (var form = new RootOnly()) Application.Run(form);
            return 0;
        }
        catch (Exception) { return 1; }
    }

    private RootOnly()
    {
        Text = "IM-Helper · 仅检查根控件 · ac18c10";
        Font = new Font("Microsoft YaHei UI", 10);
        ClientSize = new Size(620, 310);
        BackColor = Color.White;
        StartPosition = FormStartPosition.CenterScreen;
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), AutoScroll = true,
            FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var exit = new Button { AutoSize = true, Text = "退出" };
        buttons.Controls.AddRange(new Control[] { begin, cancel, exit });
        layout.Controls.AddRange(new Control[] {
            new Label { Text = "普通微信 4.2.1.11 · 单次结构核验", AutoSize = true, Font = new Font(Font, FontStyle.Bold) },
            new Label { AutoSize = true, Margin = new Padding(3, 12, 3, 12), MaximumSize = new Size(555, 0),
                Text = "开始后，在已打开的目标独立窗按 Ctrl + Alt + F8，保持它在前台，再按 Ctrl + Alt + F9 确认。每步限 15 秒。\n不读取聊天、草稿或联系人，不切窗、不发送。匹配不代表身份已核实。" },
            consent, buttons, status });
        Controls.Add(layout);
        consent.CheckedChanged += delegate { begin.Enabled = consent.Enabled && consent.Checked; };
        begin.Click += delegate { BeginSelection(); };
        cancel.Click += delegate { Complete(RootResult.Unknown); };
        exit.Click += delegate { Close(); };
        timer.Tick += delegate {
            picker.Expire();
            if (attempt != null && (interrupted || (candidate != null && !candidate.Valid))) Complete(RootResult.Unknown);
        };
        SystemEvents.SessionSwitch += Interrupt;
    }

    private void Interrupt(object sender, SessionSwitchEventArgs args) { interrupted = true; }

    private void BeginSelection()
    {
        if (attempt != null || !consent.Checked || !begin.Enabled) return;
        begin.Enabled = consent.Enabled = false;
        cancel.Enabled = true;
        interrupted = false;
        attempt = new CancellationTokenSource();
        picker = new WindowPicker(Handle);
        if (!picker.Arm(Freeze)) { Complete(RootResult.Unknown); return; }
        status.Text = "等待 Ctrl + Alt + F8";
        timer.Start();
    }

    private void Freeze(IntPtr window)
    {
        if (window == IntPtr.Zero || interrupted || attempt == null || candidate != null)
        { Complete(RootResult.Unknown); return; }
        candidate = new WindowCandidate(window);
        if (!candidate.Valid || !picker.Arm(Confirm, window)) { Complete(RootResult.Unknown); return; }
        status.Text = "候选已冻结，等待 Ctrl + Alt + F9";
    }

    private void Confirm(IntPtr window)
    {
        timer.Stop();
        var result = RootResult.Unknown;
        try
        {
            Desktop.PollWindowEvents();
            if (attempt == null || interrupted || candidate == null || !candidate.Valid) return;
            var selection = candidate.Confirm(window, Selection.Capture);
            if (selection == null || interrupted || !candidate.Valid || !selection.Valid) return;
            var proof = selection.Proof;
            var guarded = new WindowProof(proof.Handle, proof.Pid, proof.ThreadId, proof.ProcessStart, proof.Generation,
                proof.Lost, () => !interrupted && candidate != null && candidate.Valid && proof.Valid());
            var scope = new DesktopScope("root-only", "文件传输助手", false, false, attempt.Token, window, guarded);
            var check = new RootCheckEntry(new Preflight(new IMHelper.WeixinDevice.Profile()), () => new WindowsRoot());
            using (check.Run(scope))
            {
                Desktop.PollWindowEvents();
                if (guarded.Valid()) result = check.For(scope).Result;
            }
        }
        catch (Exception) { result = RootResult.Unknown; }
        finally { Complete(result); }
    }

    private void Release()
    {
        timer.Stop();
        if (picker != null) { picker.Dispose(); picker = null; }
        if (candidate != null) { candidate.Dispose(); candidate = null; }
        if (attempt != null) { attempt.Cancel(); attempt.Dispose(); attempt = null; }
    }

    private void Complete(RootResult result)
    {
        Release();
        cancel.Enabled = false;
        status.Text = "根控件兼容性：" + (result == RootResult.Match ? "匹配" : result == RootResult.Mismatch ? "不匹配" : "未知");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            SystemEvents.SessionSwitch -= Interrupt;
            Release(); timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
