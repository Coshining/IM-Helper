using System;
using System.Collections.Generic;
using System.Linq;

namespace IMHelper.Memory
{
    public sealed partial class MemoryService
    {
        readonly HashSet<Binding> atTail = new HashSet<Binding>();
        readonly Dictionary<string, Binding> owners = new Dictionary<string, Binding>();

        void Release(Binding binding)
        {
            atTail.Remove(binding);
            Binding owner;
            if (owners.TryGetValue(binding.Key, out owner) && owner == binding) owners.Remove(binding.Key);
        }

        public HistoryView ReadHistory(Binding binding)
        {
            lock (gate) return new HistoryView(Load(binding));
        }

        public bool IsCurrent(Binding binding, Guid revision)
        {
            lock (gate) return IsCurrent(binding) && Load(binding).Revision == revision;
        }

        public Guid TakeOwnership(Binding binding)
        {
            lock (gate)
            {
                var data = Load(binding);
                if (!binding.Persistent || !atTail.Contains(binding) || data.HasGap)
                    throw new InvalidOperationException("会话未核实、尚未到底或历史有缺口");
                Save(binding, data);
                owners[binding.Key] = binding;
                return data.Revision;
            }
        }

        public bool Owns(Binding binding, Guid revision)
        {
            lock (gate)
            {
                Binding owner;
                return IsCurrent(binding, revision) && atTail.Contains(binding) &&
                       owners.TryGetValue(binding.Key, out owner) && owner == binding;
            }
        }

        public void ConfirmCoverage(Binding binding)
        {
            lock (gate)
            {
                var data = Load(binding);
                if (!data.HasGap) return;
                data.HasGap = false;
                Save(binding, data);
                foreach (var target in windows.Values.Where(item => item.Key == binding.Key)) Release(target);
            }
        }

        public MergeResult Merge(Binding binding, Capture capture, bool atBottom, params Observation[] page)
        {
            lock (gate)
            {
                var data = Load(binding);
                Require.Valid(capture);
                bool older = capture == Capture.History || capture == Capture.Import;
                bool wasAtTail = atTail.Contains(binding);
                bool live = capture == Capture.Live && atBottom && wasAtTail && binding.Persistent && !data.HasGap;
                if (!atBottom || older || capture == Capture.Resume || capture == Capture.Baseline) Release(binding);
                if (!atBottom && !older) return new MergeResult(data, 0, new Guid[0]);
                if (page == null || page.Any(row => row == null)) throw new ArgumentException("page");
                if (capture == Capture.Echo && page.Any(row => row.Direction != Direction.Own))
                    throw new ArgumentException("回显只能是本人消息");
                var now = clock();
                var rows = page.Where(row => !row.Time.HasValue || row.Time > now.AddDays(-30)).ToArray();
                if (rows.Length == 0)
                {
                    Release(binding);
                    return new MergeResult(data, 0, new Guid[0]);
                }
                int? overlap = data.Locate(rows, older);
                bool gap = data.Rows.Count != 0 && !overlap.HasValue;
                int start = overlap ?? (older ? -rows.Length : data.Rows.Count);
                int prefix = Math.Max(0, -start);
                int suffix = Math.Max(0, start + rows.Length - data.Rows.Count);
                var ids = new HashSet<string>(data.Rows.Where(row => row.NativeId != null).Select(row => row.NativeId));
                var before = new List<Message>();
                var after = new List<Message>();
                for (int index = 0; index < rows.Length; index++)
                {
                    if (index >= prefix && index < rows.Length - suffix) continue;
                    var row = rows[index];
                    if (row.NativeId != null && !ids.Add(row.NativeId)) { gap = true; continue; }
                    var target = index < prefix ? before : after;
                    target.Add(new Message(row, capture, ++data.Sequence, now));
                }
                data.Rows.InsertRange(0, before);
                data.Rows.AddRange(after);
                int added = before.Count + after.Count;
                bool dirty = added != 0 || (gap && !data.HasGap);
                data.HasGap |= gap;
                if (data.HasGap || start + rows.Length < data.Rows.Count) Release(binding);
                else if (atBottom && !older) atTail.Add(binding);
                if (dirty) Save(binding, data);
                Guid[] incoming = live && overlap.HasValue && !data.HasGap ? Incoming(data, after) : new Guid[0];
                return new MergeResult(data, added, incoming);
            }
        }

        static Guid[] Incoming(Archive data, List<Message> appended)
        {
            var tail = appended.AsEnumerable().Reverse().TakeWhile(row => row.Direction == Direction.Peer).ToArray();
            if (data.Kind == ChatKind.Group && (tail.Any(row => row.Speaker == null) ||
                tail.Select(row => row.Speaker).Distinct().Count() > 1)) return new Guid[0];
            return tail.Reverse().Select(row => row.Id).ToArray();
        }
    }
}
