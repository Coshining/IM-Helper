#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IMHelper.App;

namespace IMHelper.WeixinDevice
{
    internal sealed class Unread
    {
        internal string Chat { get; set; }
        internal string Batch { get; set; }
        internal bool Group { get; set; }
        internal bool Muted { get; set; }
        internal bool Pinned { get; set; }
        internal bool Verified { get; set; }
        internal bool HintOnly { get; set; }
        internal int? Count { get; set; }
        internal string Key { get { return (Group ? "群:" : "私:") + Chat; } }
        internal bool CanOpen { get { return Verified && !String.IsNullOrWhiteSpace(Batch) && Count != 0; } }

        internal bool Matches(Unread other)
        {
            return other != null && CanOpen && other.CanOpen && Key == other.Key && Batch == other.Batch &&
                Count == other.Count && Muted == other.Muted && Pinned == other.Pinned;
        }

        public override string ToString()
        {
            if (HintOnly) return Chat + (Count.HasValue ? " · 疑似 " + Count + " 条" : " · 数量未知") + " · 仅提示";
            return Key + (Pinned ? " · 置顶" : "") + (Muted ? " · 免打扰" : "") +
                (Count.HasValue ? " · " + Count + " 条" : " · 有未读") + (CanOpen ? "" : " · 待核实");
        }
    }

    internal sealed class InboxPage
    {
        internal string Account { get; set; }
        internal string Gap { get; set; }
        internal bool Last { get; set; }
        internal Unread[] Rows { get; set; }
    }

    internal interface IInboxDevice
    {
        IEnumerable<InboxPage> Pages(bool scroll, Func<bool> valid);
        bool Open(string account, Unread expected, Func<bool> valid);
    }

    internal sealed class Inbox
    {
        private readonly DesktopScope scope;
        private readonly DesktopGate gate;
        private readonly IInboxDevice device;
        private readonly HashSet<string> attempted = new HashSet<string>();
        private readonly Dictionary<string, Unread> rows = new Dictionary<string, Unread>();
        private HashSet<string> excluded, allowed;
        private volatile bool discover;
        private int generation;
        private bool pageAccess;
        internal string Gap { get; private set; }
        internal DateTime Checked { get; private set; }
        internal Unread[] Rows { get { return rows.Values.ToArray(); } }

        internal Inbox(DesktopScope scope, DesktopGate gate, IInboxDevice device)
        {
            this.scope = scope; this.gate = gate; this.device = device;
        }

        internal void Configure(bool enabled, bool scroll, IEnumerable<string> omit, IEnumerable<string> auto)
        {
            discover = false;
            Interlocked.Increment(ref generation);
            excluded = new HashSet<string>(omit);
            allowed = new HashSet<string>(auto);
            allowed.ExceptWith(excluded);
            pageAccess = scroll;
            rows.Clear(); Gap = null; Checked = default(DateTime);
            discover = enabled && !WindowGrant.Restricted(scope) && !scope.Synthetic && scope.Stop.CanBeCanceled && !scope.Stop.IsCancellationRequested;
        }

        internal void Stop() { discover = false; Interlocked.Increment(ref generation); }

        private bool Current(int version)
        {
            return discover && version == Volatile.Read(ref generation) && !scope.Stop.IsCancellationRequested;
        }

        internal void Scan()
        {
            int version = Volatile.Read(ref generation);
            if (!Current(version)) return;
            var fresh = new Dictionary<string, Unread>();
            bool completed = false;
            string gap = null;
            using (var lease = gate.TryEnter(DesktopPriority.Unread, scope.Stop, pageAccess))
            {
                Func<bool> valid = () => Current(version) && lease != null && lease.Valid;
                try
                {
                    if (valid()) foreach (var page in device.Pages(pageAccess, valid).Take(50))
                    {
                        if (!valid()) break;
                        if (page == null || page.Account != scope.Account || page.Rows == null)
                        { gap = "账号或列表未核验"; fresh.Clear(); break; }
                        if (!String.IsNullOrEmpty(page.Gap)) gap = page.Gap;
                        foreach (var row in page.Rows)
                        {
                            if (row == null || String.IsNullOrWhiteSpace(row.Chat) || row.Count < 0)
                            { gap = "部分会话无法识别"; continue; }
                            if (excluded.Contains(row.Chat)) continue;
                            if (!row.Verified && gap == null) gap = "存在未核验会话";
                            fresh[row.Key] = row;
                        }
                        if (page.Last) { completed = true; break; }
                    }
                    if (!valid()) completed = false;
                }
                catch (Exception) { gap = "控件不可用"; }
            }
            if (!Current(version)) return;
            Gap = gap ?? (completed ? null : "桌面占用、扫描中断或未到列表末尾");
            if (Gap == null || gap == "账号或列表未核验" || rows.Values.Any(row => row.HintOnly)) rows.Clear();
            foreach (var item in fresh.Values)
            {
                if (item.Count == 0) rows.Remove(item.Key);
                else rows[item.Key] = item;
            }
            Checked = DateTime.Now;
        }

        internal bool Open(Unread item, bool automatic)
        {
            int version = Volatile.Read(ref generation);
            if (!Current(version) || item == null || !item.CanOpen || excluded.Contains(item.Chat) ||
                (automatic && !allowed.Contains(item.Chat))) return false;
            Unread latest;
            if (!rows.TryGetValue(item.Key, out latest) || latest != item) return false;
            string operation = item.Key.Length + ":" + item.Key + item.Batch;
            using (var lease = gate.TryEnter(DesktopPriority.Unread, scope.Stop, automatic))
            {
                Func<bool> valid = () => Current(version) && lease != null && lease.Valid;
                if (!valid() || !attempted.Add(operation)) return false;
                try
                {
                    if (device.Open(scope.Account, item, valid) && valid()) { rows.Remove(item.Key); return true; }
                }
                catch (Exception) { }
                if (Current(version)) Gap = "打开结果未核实，请手动检查；不重试";
                return false;
            }
        }
    }
}
#endif
