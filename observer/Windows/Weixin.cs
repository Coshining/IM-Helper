using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Automation;

internal enum Kind { Main, Chat, Unknown }

internal sealed class Target
{
    internal readonly IntPtr Handle;
    internal readonly int Pid;
    internal readonly Kind Kind;
    internal readonly string Caption;
    internal readonly long ProcessStart;
    internal readonly int ThreadId;

    internal Target(IntPtr handle, int pid, Kind kind, string caption, long processStart = 0, int threadId = 0)
    {
        Handle = handle;
        Pid = pid;
        Kind = kind;
        Caption = caption;
        ProcessStart = processStart;
        ThreadId = threadId;
    }

    internal bool IsAssistant { get { return Kind == Kind.Chat && Caption == "文件传输助手"; } }
}

internal interface IWindowSource
{
    List<Target> Discover();
}

internal interface IUnreadSource
{
    IEnumerable<string> VisibleUnreadReferences();
}

internal sealed class Weixin : IWindowSource
{
    private readonly Target requested;

    internal Weixin(Target requested = null) { this.requested = requested; }

    internal Target Resolve()
    {
        if (requested == null) return null;
        var matches = Discover().Where(window => window.Handle == requested.Handle).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static Kind Classify(string role, string caption)
    {
        if (role == "mmui::MainWindow") return Kind.Main;
        if (role == "mmui::ChatSingleWindow") return Kind.Chat;
        if (role != "Qt51514QWindowIcon" || String.IsNullOrWhiteSpace(caption)) return Kind.Unknown;
        if (caption == "微信" || caption == "Weixin") return Kind.Main;
        return caption == "文件传输助手" ? Kind.Chat : Kind.Unknown;
    }

    public List<Target> Discover()
    {
        var found = new List<Target>();
        if (requested != null)
        {
            Desktop.PollWindowEvents();
            if (WindowLifetime.SameProcess(requested))
                Inspect(found, requested.Handle, requested.Pid, requested.ProcessStart, requested.ThreadId);
            Desktop.PollWindowEvents();
            return found;
        }
        var clients = new Dictionary<int, long>();
        foreach (var client in Process.GetProcessesByName("Weixin"))
        using (client)
        {
            try
            {
                if (client.MainModule.FileVersionInfo.FileVersion == "4.2.1.11")
                    clients[client.Id] = client.StartTime.ToUniversalTime().Ticks;
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
        }
        Desktop.EnumWindows(delegate(IntPtr handle, IntPtr unused) {
            int pid;
            int thread = Desktop.GetWindowThreadProcessId(handle, out pid);
            if (thread != 0 && clients.ContainsKey(pid)) Inspect(found, handle, pid, clients[pid], thread);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static void Inspect(List<Target> found, IntPtr handle, int pid, long start, int thread)
    {
        if (!Desktop.IsWindowVisible(handle) || !Desktop.Caption(handle, true).StartsWith("Qt")) return;
        try
        {
            var role = AutomationElement.FromHandle(handle).Current.ClassName;
            var caption = Desktop.Caption(handle);
            found.Add(new Target(handle, pid, Classify(role, caption), caption, start, thread));
        }
        catch (ElementNotAvailableException) { }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    internal static void Report()
    {
        var before = Desktop.GetForegroundWindow();
        var windows = new Weixin().Discover();
        Audit.Write("discovery main=" + windows.Count(item => item.Kind == Kind.Main) +
            " chatCandidates=" + windows.Count(item => item.Kind == Kind.Chat) +
            " testReady=" + windows.Any(item => item.IsAssistant && Desktop.Clear(item, Desktop.Bounds(item.Handle))) +
            " other=" + windows.Count(item => item.Kind == Kind.Unknown) +
            " clear=" + windows.Count(item => item.Kind != Kind.Unknown && Desktop.Clear(item, Desktop.Bounds(item.Handle))) +
            " focusUnchanged=" + (before == Desktop.GetForegroundWindow()));
    }
}
