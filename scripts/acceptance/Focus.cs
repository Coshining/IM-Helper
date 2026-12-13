using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static partial class Probe
{
    private sealed class SyntheticWindow : Form
    {
        internal int Reads;
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x000D || message.Msg == 0x003D) Reads++;
            base.WndProc(ref message);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();

    [DllImport("kernel32.dll")]
    private static extern int GetCurrentThreadId();

    private static void Focus()
    {
        using (var bound = new SyntheticWindow())
        using (var other = new SyntheticWindow())
        using (var process = Process.GetCurrentProcess())
        {
            bound.Show();
            var target = New("Target", bound.Handle, process.Id, Enum.Parse(ProductType("Kind"), "Chat"),
                "synthetic", process.StartTime.ToUniversalTime().Ticks, GetCurrentThreadId());
            int identityReads = 0;
            Func<bool> authorized = () => { identityReads++; return true; };
            var device = New("IMHelper.WeixinDevice.UiaChat", target, authorized, (Func<bool>)(() => true), null, null, null);
            other.Show();
            other.Activate();
            if (GetActiveWindow() != other.Handle) throw new InvalidOperationException();
            int before = other.Reads;
            object reading = Call(device, "Read");
            Check("focus.noOtherWindowData", reading == null && other.Reads == before);
            Check("focus.checkBeforeIdentity", identityReads == 0);
        }
        string page = File.ReadAllText(Path.Combine("observer", "WeixinAdapter", "DesktopAdapter.cs"));
        string preflight = File.ReadAllText(Path.Combine("observer", "WeixinAdapter", "Preflight.cs"));
        if (page.Contains("await Task.Delay(5000") && page.Contains("preflight.Check(scope, () =>") &&
            preflight.Contains("var target = Foreground(scope)")) Check("P1.delayedUnboundForeground", false);
        else Console.WriteLine("INFO delayedBinding=reviewRequired");
    }

    private static void Picker()
    {
        var original = new IntPtr(41);
        var active = original;
        int tick = 100, armed = 0, releases = 0, callbacks = 0, reads = 0;
        Keys key = Keys.None;
        Func<int, Keys, bool> register = (number, code) => { key = code; armed++; return true; };
        Func<IntPtr> foreground = () => { reads++; return active; };
        IntPtr result = IntPtr.Zero;
        Action<IntPtr> receive = value => { result = value; callbacks++; };
        using (var picker = (IDisposable)New("WindowPicker", register, (Action<int>)(number => releases++),
            foreground, (Func<int>)(() => tick)))
        {
            Check("root.armF8", (bool)Call(picker, "Arm", receive, IntPtr.Zero) && key == Keys.F8 &&
                !(bool)Call(picker, "Arm", receive, IntPtr.Zero));
            Call(picker, "Select", ++tick);
            Call(picker, "Select", ++tick);
            Check("root.freezeOnce", callbacks == 1 && result == original && releases == 1 && reads == 1);
            Check("root.armF9", (bool)Call(picker, "Arm", receive, original) && key == Keys.F9);
            Call(picker, "Select", ++tick);
            Call(picker, "Select", ++tick);
            Check("root.confirmOnce", callbacks == 2 && result == original && releases == 2 && reads == 2);
            Call(picker, "Arm", receive, original);
            active = new IntPtr(42);
            Call(picker, "Select", ++tick);
            Check("root.otherWindow", result == IntPtr.Zero && callbacks == 3 && reads == 3);
            Call(picker, "Arm", receive, original);
            tick += 15000;
            Call(picker, "Expire");
            Check("root.expired", result == IntPtr.Zero && callbacks == 4 && reads == 3 && armed == releases);
        }
    }

    private static void RootEntry()
    {
        const string mode = "普通微信 · 仅检查根控件";
        const string daily = "微信日常 · 独立授权";
        var observers = (IDictionary)Get(modules, "Observers");
        var root = (Delegate)observers[mode];
        Check("root.distinctEntry", root.Method.Name == "Run" && root.Target.GetType().Name == "RootCheckEntry" &&
            observers.Keys.Cast<string>().Where(name => name != mode).All(name => ((Delegate)observers[name]).Target != root.Target));
        using (var console = (Form)New("ConsoleWindow", modules))
        {
            var modes = (ComboBox)Get(console, "Mode");
            modes.SelectedItem = mode;
            Check("root.explicitMode", modes.Text == mode && (bool)Get(console, "AssistantOnly") &&
                ((Button)Get(console, "Start")).Text.Contains("选窗"));
            ((CheckBox)Get(console, "Consent")).Checked = true;
            modes.SelectedItem = daily;
            Check("root.dailySeparate", modes.Text == daily && !(bool)Get(console, "AssistantOnly") &&
                !((CheckBox)Get(console, "Consent")).Checked);
        }
        int count = 0;
        Action increment = () => count++;
        Expression<Func<object>> factory = () => CountRoot(increment);
        var create = Expression.Lambda(Expression.Convert(factory.Body, ProductType("IMHelper.WeixinDevice.IRootProperties"))).Compile();
        var entry = New("IMHelper.WeixinDevice.RootCheckEntry", Get(root.Target, "preflight"), create);
        var handle = new IntPtr(42);
        var proof = New("WindowProof", handle, 100, 120, 111L, 1L, Lifetime.Token, (Func<bool>)(() => true));
        foreach (var name in new[] { "other", "文件传输助手", "文件传输助手" })
        {
            var scope = New("DesktopScope", "qa-local", name, false, false, Lifetime.Token, handle, proof);
            using (var noChat = (IDisposable)Call(entry, "Run", scope))
                if (Get(noChat, "Current") != null) throw new InvalidOperationException();
            if (name == "other") Check("root.nonTarget", count == 0);
        }
        Check("root.sameProofOtherScope", count == 0);
        var valid = New("WindowProof", handle, 100, 120, 111L, 2L, Lifetime.Token, (Func<bool>)(() => true));
        var allowed = New("DesktopScope", "qa-local", "文件传输助手", false, false, Lifetime.Token, handle, valid);
        for (int attempt = 0; attempt < 2; attempt++) ((IDisposable)Call(entry, "Run", allowed)).Dispose();
        Check("root.factoryOnce", count == 1 && Get(Call(entry, "For", allowed), "Result").ToString() == "Unknown");
        var code = File.ReadAllText(Path.Combine("observer", "WeixinAdapter", "Root", "Compatibility.cs"));
        Check("root.elementOnly", code.Contains("TreeScope.Element") && code.Contains("AutomationElement.FromHandle(original)") &&
            !new[] { "FindFirst", "FindAll", "TreeWalker", "TreeScope.Children", "TreeScope.Descendants", "Current.Name",
                "ValuePattern", "TextPattern", "Clipboard", "CopyFromScreen" }.Any(code.Contains));
    }

    private static object CountRoot(Action count) { count(); return null; }
}
