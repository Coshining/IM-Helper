using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using IMHelper.Decisions;

internal static partial class Probe
{
    private static Button Command(Control pane, string name)
    {
        var commands = (IDictionary)Get(pane, "Commands");
        return (Button)commands[Enum.Parse(ProductType("DesktopAction"), name)];
    }

    private static void BindDemo(Control pane, Scenario scenario, int round, params string[] inputs)
    {
        var sample = Turn(scenario.Alpha, round, round == 1, inputs);
        object chat = New("ObservedChat", Get(sample, "View"), IntPtr.Zero, round, round == 1, null);
        Call(pane, "Bind", scenario.Alpha, chat, (Func<bool>)(() => scenario.Verified), round > 1);
        if (!(bool)Get(Get(Get(pane, "Current"), "Scope"), "Synthetic")) throw new InvalidOperationException();
    }

    private static void Pane()
    {
        var source = File.ReadAllText(Path.Combine(Environment.CurrentDirectory, "observer", "App", "ReplyPane.cs"));
        if (!source.Contains("if (Current.Scope.Synthetic) Buffer = Body.Text;") ||
            source.Split(new[] { "Clipboard." }, StringSplitOptions.None).Length != 2)
            throw new InvalidOperationException();
        using (var scenario = new Scenario("pane"))
        {
            object desktop = New("DesktopModules");
            desktop.GetType().GetProperty("Actions", Instance).SetValue(desktop, scenario.Adapter, null);
            using (var pane = (Control)New("ReplyPane", desktop))
            {
                var body = (TextBox)Get(pane, "Body");
                var basis = (Label)Get(pane, "Basis");
                var copy = (Button)Get(pane, "Copy");
                var confirm = Command(pane, "Confirm");
                Check("T03.unboundDisabled", !copy.Enabled && !confirm.Enabled);
                BindDemo(pane, scenario, 1, "周六开门吗？");
                Check("T03.demoFixture", body.Text.Contains("周六") && basis.Text.Contains("门店") && basis.Text.Contains("v1"));
                string first = body.Text;
                ((Button)Get(pane, "Alternate")).PerformClick();
                Check("T03.alternate", body.Text != first && body.Text.Contains("10:00") && body.Text.Contains("17:00"));
                copy.PerformClick();
                Check("T03.copyCandidate", (string)Get(pane, "Buffer") == body.Text && !body.Text.Contains("风险") && scenario.Sent.Length == 0);
                body.Text = "QA-fixture\r\n明天见🌤";
                copy.PerformClick();
                Check("T03.copyEditedBody", (string)Get(pane, "Buffer") == "QA-fixture\r\n明天见🌤" && scenario.Sent.Length == 0);
                BindDemo(pane, scenario, 2, "那家呢", "周六开吗");
                Check("T03.resetOldBuffer", Get(pane, "Buffer") == null && !body.Text.Contains("QA-fixture"));
                Check("T03.demoFollowUp", basis.Text.Contains("门店") && body.Text.Contains("周六"));
                Check("ui.recipient", confirm.Text.Contains("alpha") && body.AcceptsReturn);
                BindDemo(pane, scenario, 3, "你好");
                Command(pane, "Manage").PerformClick();
                scenario.Tick(1);
                BindDemo(pane, scenario, 4, "谢谢");
                Check("T06.paneCountdown", scenario.Engine.Read("alpha").Status == Stage.Countdown &&
                    ((Label)Get(pane, "Feedback")).Text.Contains("不客气"));
                body.Text = "我来编辑";
                scenario.Tick(7);
                Check("T06.editInterrupts", scenario.Sent.Length == 0 && (int)Get(scenario.Adapter, "Managed") == 0);
                scenario.Verified = false;
                copy.PerformClick();
                Check("T18.staleAction", Get(pane, "Current") == null && !confirm.Enabled && !copy.Enabled &&
                    Get(pane, "Buffer") == null && body.Text.Length == 0);
                scenario.Verified = true;
                BindDemo(pane, scenario, 5, "周六开门吗？");
                var tone = (ComboBox)Get(pane, "Tone");
                var handle = tone.Handle;
                tone.Text = "只回答营业时间";
                if (handle == IntPtr.Zero || tone.Text != "只回答营业时间") throw new InvalidOperationException();
                var beta = Scope("beta");
                var turn = Turn(beta, 6, true, "你好");
                var chat = New("ObservedChat", Get(turn, "View"), IntPtr.Zero, 6, true, null);
                Call(pane, "Bind", beta, chat, (Func<bool>)(() => true), false);
                Check("ui.newRecipient", confirm.Text.Contains("beta"));
                Check("ui.clearConstraint", !tone.Text.Contains("营业时间"));
            }
        }
        var logs = Directory.GetFiles(Path.Combine(Environment.CurrentDirectory, "logs"), "*.log");
        Check("T18.cleanLogs", logs.Length > 0 && logs.All(file => !File.ReadAllText(file).Contains("QA-fixture")));
    }
}
