using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class QueueChecks
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attributes);
    [DllImport("user32.dll")] private static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr handle, int msg, IntPtr id, IntPtr payload);
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static Assembly product;
    private static int failures;

    private static void Check(string test, bool passed)
    {
        Console.WriteLine((passed ? "PASS " : "FAIL ") + test);
        if (!passed) failures++;
    }

    private static object New(string name, params object[] args)
    {
        return Activator.CreateInstance(product.GetType(name, true), Flags, null, args, null);
    }

    private static object Get(object owner, string name)
    {
        return owner.GetType().GetField(name, Flags).GetValue(owner);
    }

    private static void Set(object owner, string name, object value)
    {
        owner.GetType().GetField(name, Flags).SetValue(owner, value);
    }

    private static object Call(object owner, string name, params object[] args)
    {
        return owner.GetType().GetMethod(name, Flags).Invoke(owner, args);
    }

    private static void Post(Form form, int id, Keys code)
    {
        Thread.Sleep(32);
        if (!PostMessage(form.Handle, 0x312, new IntPtr(id), new IntPtr(((int)code << 16) | 3)))
            throw new InvalidOperationException();
        Application.DoEvents();
    }

    private static void Pump()
    {
        int registered = 0, releases = 0, reads = 0, callbacks = 0;
        IntPtr active = new IntPtr(17), outcome = IntPtr.Zero;
        Keys code = Keys.None;
        Func<int, Keys, bool> register = (id, key) => { registered = id; code = key; return true; };
        Action<int> unregister = id => { if (id == registered) releases++; };
        Func<IntPtr> foreground = () => { reads++; return active; };
        using (var form = (Form)New("RootOnly"))
        using (var picker = (IDisposable)New("IMHelper.App.WindowPicker", register, unregister, foreground,
            (Func<int>)(() => Environment.TickCount)))
        {
            form.Show();
            Set(picker, "owner", form.Handle);
            Action<IntPtr> second = handle => { callbacks++; outcome = handle; };
            Action<IntPtr> first = handle => {
                callbacks++;
                if (handle == active) Call(picker, "Arm", second, handle);
            };
            Check("queue.arm", (bool)Call(picker, "Arm", first, IntPtr.Zero) && code == Keys.F8);
            int firstId = registered;
            Post(form, firstId, Keys.F8);
            Check("queue.freeze", callbacks == 1 && reads == 1 && code == Keys.F9 && firstId != registered);
            Post(form, firstId, Keys.F8);
            Check("queue.oldIgnored", callbacks == 1 && reads == 1);
            Post(form, registered, Keys.F9);
            Check("queue.confirm", outcome == active && callbacks == 2 && reads == 2 && releases == 2);
            Call(picker, "Arm", second, active);
            active = new IntPtr(19);
            Post(form, registered, Keys.F9);
            Check("queue.lost", outcome == IntPtr.Zero && callbacks == 3 && releases == 3);
            Call(picker, "Arm", second, active);
            Set(form, "picker", picker);
            var token = new CancellationTokenSource();
            Set(form, "attempt", token);
            var stopped = token.Token;
            var candidate = New("IMHelper.App.WindowCandidate", active, foreground);
            Set(form, "candidate", candidate);
            Call(candidate, "Changed", IntPtr.Zero);
            Call(form, "Confirm", active);
            Post(form, registered, Keys.F9);
            Check("form.lostRelease", stopped.IsCancellationRequested && callbacks == 3 && releases == 4 &&
                Get(form, "candidate") == null && Get(form, "picker") == null && Get(form, "attempt") == null &&
                !((System.Windows.Forms.Timer)Get(form, "timer")).Enabled && ((Label)Get(form, "status")).Text.EndsWith("未知"));
        }
    }

    private static void Retention(string name, string label)
    {
        using (var form = (Form)New("RootOnly"))
        {
            form.Show();
            var consent = (CheckBox)Get(form, "consent");
            var begin = (Button)Get(form, "begin");
            Check("form.optIn." + name, !consent.Checked && !begin.Enabled);
            consent.Checked = true;
            begin.Enabled = consent.Enabled = false;
            var cancel = (Button)Get(form, "cancel");
            cancel.Enabled = true;
            var result = Enum.Parse(product.GetType("IMHelper.WeixinDevice.RootResult"), name);
            if (name == "Unknown") cancel.PerformClick();
            else Call(form, "Complete", result);
            form.Hide(); form.Show(); Application.DoEvents();
            Check("form.retained." + name, ((Label)Get(form, "status")).Text == "根控件兼容性：" + label &&
                !begin.Enabled && !consent.Enabled && !cancel.Enabled);
        }
    }

    private static int Main()
    {
        var desktop = CreateDesktop("RootQA" + Guid.NewGuid().ToString("N"), IntPtr.Zero, IntPtr.Zero, 0, 0xc3, IntPtr.Zero);
        if (desktop == IntPtr.Zero) return 1;
        int result = 1;
        try
        {
            var worker = new Thread(() => {
                if (!SetThreadDesktop(desktop)) return;
                try
                {
                    product = Assembly.LoadFrom(Path.GetFullPath("RootOnly.exe"));
                    Check("entry", product.EntryPoint.DeclaringType.Name == "RootOnly");
                    Pump();
                    Retention("Match", "匹配");
                    Retention("Mismatch", "不匹配");
                    Retention("Unknown", "未知");
                    result = failures == 0 ? 0 : 2;
                }
                catch (Exception error) { Console.WriteLine("ERROR probe=" + error.GetBaseException().GetType().Name); }
            });
            worker.IsBackground = true;
            worker.Start();
            return worker.Join(15000) ? result : 1;
        }
        finally { CloseDesktop(desktop); }
    }
}
