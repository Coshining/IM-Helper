using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;

namespace IMHelper.Moments
{
    internal static class Compatibility
    {
        internal static string Check(bool allowed, bool synthetic, CancellationToken stop, Func<string> inspect)
        {
            if (!allowed || synthetic || !stop.CanBeCanceled || stop.IsCancellationRequested) return "未授权或已取消";
            try
            {
                string result = inspect();
                return stop.IsCancellationRequested ? "已取消" : result;
            }
            catch (OperationCanceledException) { return "已取消"; }
            catch (Exception) { return "无法读取控件结构"; }
        }

        static AutomationElement Unique(AutomationElement root, string id, ControlType type = null)
        {
            if (String.IsNullOrWhiteSpace(id)) return null;
            var matches = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
            if (matches.Count != 1) return null;
            var item = matches[0].Current;
            if (item.ProcessId != root.Current.ProcessId || item.IsOffscreen || !item.IsEnabled ||
                item.BoundingRectangle.IsEmpty || type != null && item.ControlType != type) return null;
            return matches[0];
        }

        static List<AutomationElement> Windows(CancellationToken stop)
        {
            var clients = new HashSet<int>();
            foreach (var process in Process.GetProcessesByName("Weixin"))
            using (process)
            {
                stop.ThrowIfCancellationRequested();
                if (process.MainModule.FileVersionInfo.FileVersion == "4.2.1.11") clients.Add(process.Id);
            }
            var handles = new List<IntPtr>();
            Desktop.EnumWindows(delegate(IntPtr handle, IntPtr ignored) {
                int pid;
                Desktop.GetWindowThreadProcessId(handle, out pid);
                if (clients.Contains(pid) && !Desktop.Bounds(handle).IsEmpty) handles.Add(handle);
                return !stop.IsCancellationRequested;
            }, IntPtr.Zero);
            var windows = new List<AutomationElement>();
            foreach (var handle in handles)
            {
                stop.ThrowIfCancellationRequested();
                var item = AutomationElement.FromHandle(handle);
                if (clients.Contains(item.Current.ProcessId) && item.Current.FrameworkId == "Qt") windows.Add(item);
            }
            return windows;
        }

        internal static string Inspect(string accountControl, string authorControl, CancellationToken stop)
        {
            var windows = Windows(stop);
            var main = windows.FindAll(node => node.Current.ClassName == "mmui::MainWindow");
            var feeds = windows.FindAll(node => node.Current.ClassName == "mmui::SNSWindow");
            if (main.Count != 1 || feeds.Count != 1 || main[0].Current.ProcessId != feeds[0].Current.ProcessId)
                return "需要同进程唯一可见的微信 4.2.1.11 主窗及朋友圈窗";
            stop.ThrowIfCancellationRequested();
            var list = Unique(feeds[0], "sns_list", ControlType.List);
            if (list == null) return "未找到唯一可见的动态列表";
            object pattern;
            bool scroll = list.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern);
            bool account = Unique(main[0], accountControl) != null;
            bool cells = false, authors = true;
            var items = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            foreach (AutomationElement row in items)
            {
                stop.ThrowIfCancellationRequested();
                if (row.Current.IsOffscreen || row.Current.ClassName != "mmui::TimeLineContentCell" ||
                    !list.Current.BoundingRectangle.Contains(row.Current.BoundingRectangle)) continue;
                cells = true;
                if (Unique(row, authorControl) == null) authors = false;
            }
            return "列表可见　滚动接口：" + (scroll ? "有" : "无") + "　账号控件：" + (account ? "有" : "未确认") +
                "　作者控件：" + (!cells ? "无完整行" : authors ? "有" : "未确认");
        }
    }
}
