using System;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Editor = IMHelper.WeixinDevice.Editor;

internal static partial class Checks
{
    private sealed class Fixture : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    private static void Window()
    {
        using (var form = new Fixture { Text = "合成控件验证", ShowInTaskbar = false, Opacity = 0.02 })
        using (var clicked = new ManualResetEvent(false))
        {
            var text = new TextBox { Name = "chat_input_field", Dock = DockStyle.Top };
            var send = new Button { Text = "发送", Dock = DockStyle.Bottom };
            send.Click += delegate { clicked.Set(); };
            form.Controls.Add(text); form.Controls.Add(send);
            Exception error = null;
            form.Shown += delegate {
                var handle = form.Handle;
                var thread = new Thread(() => {
                    try
                    {
                        var root = AutomationElement.FromHandle(handle);
                        using (var stop = new CancellationTokenSource())
                        {
                            var scope = new IMHelper.App.DesktopScope("acct", "文件传输助手", false, false, stop.Token);
                            var check = new IMHelper.WeixinDevice.Preflight(new IMHelper.WeixinDevice.Profile());
                            Check(check.Inspect(scope, root, () => true).Contains("未读取草稿"), "identity fail closed");
                            var wrong = new IMHelper.WeixinDevice.Profile {
                                Account = candidate => "other", Contact = candidate => scope.Contact,
                                Round = (candidate, list) => { throw new InvalidOperationException("unexpected read"); } };
                            check = new IMHelper.WeixinDevice.Preflight(wrong);
                            Check(check.Inspect(scope, root, () => true).Contains("未读取草稿"), "wrong account");
                            wrong.Account = candidate => scope.Account;
                            wrong.Contact = candidate => "other";
                            Check(check.Inspect(scope, root, () => true).Contains("未读取草稿"), "wrong contact");
                        }
                        var edit = IMHelper.WeixinDevice.Elements.Unique(root, ControlType.Edit, null);
                        Check(edit != null, "editor");
                        var editor = new Editor(root, edit.Current.AutomationId);
                        Check(editor.Id != null, "bind");
                        Check(editor.Value == "", "value");
                        const string body = "合成😀";
                        Check(!editor.Fill(body, () => false) && editor.Fill(body, () => true), "fill");
                        var fresh = new Editor(root, edit.Current.AutomationId);
                        Check(fresh.Value == body && !fresh.Fill("覆盖", () => true), "check");
                        Check(!fresh.Invoke("错误", () => true) && !clicked.WaitOne(0), "wrong");
                        Check(fresh.Invoke(body, () => true) && clicked.WaitOne(2000), "invoke");
                    }
                    catch (Exception failure) { error = failure; }
                    finally { form.BeginInvoke(new Action(form.Close)); }
                });
                thread.IsBackground = true;
                thread.Start();
            };
            Application.Run(form);
            if (error != null) { Console.WriteLine(error.GetType().Name + " " + error.Message); throw error; }
        }
        Console.WriteLine("synthetic WinForms UIA editor + button pass");
    }
}
