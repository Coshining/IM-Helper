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

        void Pause(string key)
        {
            foreach (var target in windows.Values.Where(item => item.Key == key)) Release(target);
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
                Pause(binding.Key);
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
                var latest = rows[rows.Length - 1];
                if (!older && latest.SourcePosition > 0 && latest.SourcePosition <= data.TailPosition)
                {
                    if (latest.SourcePosition == data.TailPosition &&
                        data.Rows[data.Rows.Count - 1].Matches(latest) && atBottom && !data.HasGap)
                        atTail.Add(binding);
                    else Release(binding);
                    return new MergeResult(data, 0, new Guid[0]);
                }
                int? overlap = data.Locate(rows, older);
                bool gap = data.Rows.Count != 0 && !overlap.HasValue;
                int start = overlap ?? (older ? -rows.Length : data.Rows.Count);
                int prefix = Math.Max(0, -start);
                int suffix = Math.Max(0, start + rows.Length - data.Rows.Count);
                bool edited = false;
                for (int index = prefix; index < rows.Length - suffix; index++)
                {
                    var stored = data.Rows[start + index];
                    var observed = rows[index];
                    if (!stored.Active || stored.NativeId == null || observed.NativeId == null) continue;
                    if (stored.Direction != observed.Direction || stored.Speaker != observed.Speaker || stored.Kind != observed.Kind)
                    {
                        gap = true;
                        continue;
                    }
                    if (stored.HasText(observed)) continue;
                    gap = true;
                    if (older || capture != Capture.Live || stored.State == SourceState.Corrected) continue;
                    data.Items.RemoveAll(item => item.Sources.Contains(stored.Id));
                    stored.Change(SourceState.Corrected, observed.Text);
                    edited = true;
                }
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
                bool dirty = edited || added != 0 || (gap && !data.HasGap);
                data.HasGap |= gap;
                if (data.HasGap) Pause(binding.Key);
                else if (start + rows.Length < data.Rows.Count) Release(binding);
                else if (atBottom && !older)
                {
                    atTail.Add(binding);
                    if (capture == Capture.Baseline || capture == Capture.Resume)
                        dirty |= data.RecordBaseline(latest.SourcePosition);
                }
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
