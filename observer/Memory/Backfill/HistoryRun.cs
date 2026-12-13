#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.App;

namespace IMHelper.Memory
{
    internal enum HistoryStop { Boundary, Range, Unchanged, Gap, Cancelled, Busy, Denied, Limit, Failed }

    internal sealed class HistoryReport
    {
        internal int Pages, Added;
        internal bool Gap, Restored;
        internal HistoryStop Reason = HistoryStop.Denied;
    }

    internal sealed class HistoryRun
    {
        readonly MemoryBridge bridge;
        readonly DesktopScope scope;
        readonly string plugin, title;
        readonly IHistorySource source;
        readonly HistoryTarget target;
        readonly DesktopGate gate;
        readonly HistoryReport report = new HistoryReport();
        Guid revision;
        int started;

        internal HistoryRun(MemoryBridge bridge, DesktopScope scope, string plugin, string title, Guid revision,
            IHistorySource source, HistoryTarget target, DesktopGate gate)
        {
            this.bridge = bridge;
            this.scope = scope;
            this.plugin = plugin;
            this.title = title;
            this.revision = revision;
            this.source = source;
            this.target = target;
            this.gate = gate;
        }

        bool Authorized()
        {
            if (!target.Valid(scope, plugin, title)) return false;
            using (var archive = new DesktopArchive(bridge.Root, scope, plugin, title, false, bridge.Allowed))
                return archive.Chat != null && archive.Service.Allowed(archive.Chat, false) &&
                    archive.Service.IsCurrent(archive.Chat, revision);
        }

        internal async Task<HistoryReport> RunAsync(HistoryRange range, CancellationToken cancel)
        {
            if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("补录请求已使用");
            if (source == null || target == null || range == null || !cancel.CanBeCanceled || cancel.IsCancellationRequested ||
                !Authorized()) return report;
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop, scope.PrivacyToken(plugin),
                target.Permission, target.Title.Identity.Revoked, cancel))
            using (var lease = gate.TryEnter(DesktopPriority.History, lifetime.Token))
            {
                if (lease == null) { report.Reason = HistoryStop.Busy; return report; }
                var visit = new HistoryVisit(target, range, lifetime.Token, () => lease.Valid && target.Valid(scope, plugin, title));
                if (!visit.Valid || !source.TrySuspend(visit)) return report;
                try
                {
                    report.Reason = await ReadPages(visit, lifetime);
                    if (visit.Valid) report.Restored = await Wait(source.RestoreAsync(visit), visit, lifetime) && visit.Valid;
                }
                catch (OperationCanceledException) { report.Reason = HistoryStop.Cancelled; }
                catch (Exception) { report.Reason = HistoryStop.Failed; }
                finally
                {
                    try { lifetime.Cancel(); }
                    finally { source.End(visit, report.Restored); }
                }
            }
            return report;
        }

        static async Task<TResult> Wait<TResult>(Task<TResult> task, HistoryVisit visit, CancellationTokenSource lifetime)
        {
            while (!task.IsCompleted)
            {
                if (!visit.Valid) lifetime.Cancel();
                await Task.WhenAny(task, Task.Delay(50));
            }
            var result = await task;
            if (!visit.Valid) throw new OperationCanceledException();
            return result;
        }

        async Task<HistoryStop> ReadPages(HistoryVisit visit, CancellationTokenSource lifetime)
        {
            string cursor = null;
            int unchanged = 0;
            var selection = new HistorySelection(visit.Range);
            while (report.Pages < 100)
            {
                if (!visit.Valid || !Authorized()) throw new OperationCanceledException();
                var page = await Wait(source.ReadAsync(visit, cursor), visit, lifetime);
                if (page == null || page.Visit != visit || page.Cursor != cursor || page.Rows.Count > 500 ||
                    page.Rows.Any(row => row == null || (scope.Group && row.Direction == Direction.Peer && row.Speaker == null)))
                    return HistoryStop.Failed;
                report.Pages++;
                var rows = selection.Include(page);
                bool broken = page.Gap || selection.Gap || (!page.Boundary && String.IsNullOrWhiteSpace(page.Next));
                using (var record = new DesktopArchive(bridge.Root, scope, plugin, title, false, bridge.Allowed))
                {
                    record.Check();
                    var service = record.Service;
                    if (!service.Allowed(record.Chat, false) || !service.IsCurrent(record.Chat, revision) || !visit.Valid)
                        throw new OperationCanceledException();
                    var result = service.Merge(record.Chat, Capture.History, false, rows);
                    if (broken) service.MarkHistoryGap(record.Chat);
                    revision = result.Revision;
                    report.Added += result.Added;
                    report.Gap |= result.HasGap || broken;
                    if (rows.Length != 0 || page.Rows.Count == 0) unchanged = result.Added == 0 ? unchanged + 1 : 0;
                }
                if (broken) return HistoryStop.Gap;
                if (selection.Complete) return HistoryStop.Range;
                if (page.Boundary) return HistoryStop.Boundary;
                if (unchanged >= 2) return HistoryStop.Unchanged;
                cursor = page.Next;
            }
            return HistoryStop.Limit;
        }
    }

    internal sealed class HistorySelection
    {
        readonly HistoryRange range;
        Observation[] previous;
        int consumed;
        internal bool Complete { get; private set; }
        internal bool Gap { get; private set; }

        internal HistorySelection(HistoryRange range) { this.range = range; }

        internal Observation[] Include(HistoryPage page)
        {
            var rows = page.Rows.ToArray();
            if (rows.Length == 0) return rows;
            int overlap = previous == null ? 0 : Math.Min(previous.Length, rows.Length);
            while (overlap > 0 && !rows.Skip(rows.Length - overlap).Select((row, index) => Same(row, previous[index])).All(match => match))
                overlap--;
            if (previous != null && overlap == 0) Gap = true;
            previous = rows;
            if (range.Count > 0)
            {
                int take = Math.Min(range.Count - consumed + overlap, rows.Length);
                consumed += take - overlap;
                Complete = consumed >= range.Count;
                return rows.Skip(rows.Length - take).ToArray();
            }
            var selected = new List<Observation>();
            foreach (var row in rows)
            {
                if (!row.Time.HasValue || row.Precision == Precision.Unknown) { Gap = true; continue; }
                long start = Observation.Start(row.Time.Value, row.Precision);
                long end = start + Observation.Unit(row.Precision);
                if (end <= range.From.Value.UtcTicks) Complete = true;
                else if (start >= range.From.Value.UtcTicks && end <= range.Until.Value.UtcTicks) selected.Add(row);
                else if (start < range.Until.Value.UtcTicks) Gap = true;
            }
            return selected.ToArray();
        }

        static bool Same(Observation left, Observation right)
        {
            if (left.NativeId != null && right.NativeId != null) return left.NativeId == right.NativeId;
            return left.Direction == right.Direction && left.Kind == right.Kind && left.Speaker == right.Speaker &&
                left.Digest == right.Digest && left.Time == right.Time;
        }
    }

    public sealed partial class MemoryService
    {
        internal void MarkHistoryGap(Binding binding)
        {
            lock (gate)
            {
                var data = Load(binding);
                Pause(binding.Key);
                if (data.HasGap) return;
                data.HasGap = true;
                Save(binding, data);
            }
        }
    }
}
#endif
