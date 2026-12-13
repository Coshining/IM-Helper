#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.App;
using IMHelper.Memory;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        internal readonly Dictionary<string, IHistorySource> HistorySources =
            new Dictionary<string, IHistorySource>(StringComparer.Ordinal);
    }
}

namespace IMHelper.Memory
{
    internal interface IHistorySource
    {
        HistoryTarget Preview(DesktopScope scope);
        bool TrySuspend(HistoryVisit visit);
        Task<HistoryPage> ReadAsync(HistoryVisit visit, string cursor);
        Task<bool> RestoreAsync(HistoryVisit visit);
        void End(HistoryVisit visit, bool restored);
    }

    internal sealed class HistoryTarget
    {
        internal readonly VerifiedChatTitle Title;
        internal readonly IntPtr Window;
        internal readonly CancellationToken Permission;
        readonly Func<bool> recheck;

        internal HistoryTarget(VerifiedChatTitle title, IntPtr window, CancellationToken permission, Func<bool> recheck)
        {
            Title = title;
            Window = window;
            Permission = permission;
            this.recheck = recheck;
        }

        internal bool Valid(DesktopScope scope, string plugin, string title)
        {
            return !scope.Synthetic && scope.Stop.CanBeCanceled && !scope.Stop.IsCancellationRequested &&
                scope.SelectedWindow == null && scope.AuthorizedWindow == IntPtr.Zero && Window != IntPtr.Zero &&
                Permission.CanBeCanceled && !Permission.IsCancellationRequested && Title != null && Title.Value == title &&
                Title.Identity != null && Title.Identity.Plugin == plugin && Title.Identity.Valid(scope) &&
                recheck != null && recheck();
        }
    }

    internal sealed class HistoryRange
    {
        internal readonly int Count;
        internal readonly DateTimeOffset? From, Until;

        internal HistoryRange(int count)
        {
            if (count < 1 || count > 5000) throw new ArgumentOutOfRangeException("count");
            Count = count;
        }

        internal HistoryRange(DateTimeOffset from, DateTimeOffset until)
        {
            if (until <= from) throw new ArgumentOutOfRangeException("until");
            From = from;
            Until = until;
        }

        internal string Description
        {
            get
            {
                return Count > 0 ? "最近 " + Count + " 条" : From.Value.ToString("yyyy-MM-dd") + " 至 " +
                    Until.Value.AddDays(-1).ToString("yyyy-MM-dd");
            }
        }
    }

    internal sealed class HistoryVisit
    {
        internal readonly HistoryTarget Target;
        internal readonly HistoryRange Range;
        internal readonly CancellationToken Stop;
        readonly Func<bool> current;

        internal HistoryVisit(HistoryTarget target, HistoryRange range, CancellationToken stop, Func<bool> current)
        {
            Target = target;
            Range = range;
            Stop = stop;
            this.current = current;
        }

        internal bool Valid { get { return !Stop.IsCancellationRequested && current(); } }
    }

    internal sealed class HistoryPage
    {
        internal readonly HistoryVisit Visit;
        internal readonly string Cursor, Next;
        internal readonly bool Boundary, Gap;
        internal readonly ReadOnlyCollection<Observation> Rows;

        internal HistoryPage(HistoryVisit visit, string cursor, string next, bool boundary, bool gap,
                             IEnumerable<Observation> rows)
        {
            Visit = visit;
            Cursor = cursor;
            Next = next;
            Boundary = boundary;
            Gap = gap;
            Rows = Array.AsReadOnly(rows.Take(501).ToArray());
        }
    }
}
#endif
