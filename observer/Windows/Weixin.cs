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

    internal Target(IntPtr handle, int pid, Kind kind, string caption)
    {
        Handle = handle;
        Pid = pid;
        Kind = kind;
        Caption = caption;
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
    internal static Kind Classify(string role, string caption)
    {
        if (role == "mmui::MainWindow") return Kind.Main;
        if (role == "mmui::ChatSingleWindow") return Kind.Chat;
        if (role != "Qt51514QWindowIcon" || String.IsNullOrWhiteSpace(caption)) return Kind.Unknown;
        if (caption == "微信" || caption == "Weixin") return Kind.Main;
        string[] excluded = { "朋友圈", "聊天记录", "设置", "通讯录管理", "聊天文件", "微信音视频通话", "收藏", "搜一搜", "视频号" };
        return excluded.Contains(caption) ? Kind.Unknown : Kind.Chat;
    }

    public List<Target> Discover()
    {
        var found = new List<Target>();
        var clients = new HashSet<int>();
        foreach (var client in Process.GetProcessesByName("Weixin"))
        using (client)
        {
            try
            {
                if (client.MainModule.FileVersionInfo.FileVersion == "4.2.1.11") clients.Add(client.Id);
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
        }
        Desktop.EnumWindows(delegate(IntPtr handle, IntPtr unused) {
            int pid;
            Desktop.GetWindowThreadProcessId(handle, out pid);
            if (!clients.Contains(pid) || !Desktop.IsWindowVisible(handle) ||
                !Desktop.Caption(handle, true).StartsWith("Qt")) return true;
            try
            {
                var role = AutomationElement.FromHandle(handle).Current.ClassName;
                var caption = Desktop.Caption(handle);
                found.Add(new Target(handle, pid, Classify(role, caption), caption));
            }
            catch (ElementNotAvailableException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            return true;
        }, IntPtr.Zero);
        return found;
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
