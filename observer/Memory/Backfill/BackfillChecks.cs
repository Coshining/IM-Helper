#if IMHELPER_APP && MEMORY_CHECKS
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.App;

namespace IMHelper.Memory
{
    internal sealed class BackfillChecks : IHistorySource
    {
        HistoryTarget target;
        Observation[][] pages;
        int reads, restored, ended;
        Action duringRead;
        bool gap;

        public HistoryTarget Preview(DesktopScope scope) { return target; }
        public bool TrySuspend(HistoryVisit visit) { return visit.Target == target && visit.Valid; }
        public Task<HistoryPage> ReadAsync(HistoryVisit visit, string cursor)
        {
            if (!visit.Valid) throw new OperationCanceledException();
            if (duringRead != null) duringRead();
            var rows = pages[reads++];
            return Task.FromResult(new HistoryPage(visit, cursor, reads.ToString(), reads == pages.Length, gap, rows));
        }

        public Task<bool> RestoreAsync(HistoryVisit visit) { restored++; return Task.FromResult(visit.Valid); }
        public void End(HistoryVisit visit, bool success) { ended++; }

        internal static void Run(string path, Action<bool, string> check)
        {
            using (var session = new CancellationTokenSource())
            using (var grant = new CancellationTokenSource())
            using (var cancel = new CancellationTokenSource())
            {
                var scope = new DesktopScope("account", "id", false, false, session.Token);
                var identity = new VerifiedIdentity("demo", "account", "id", false, null, 1, 2, 3, session.Token, () => true, 10);
                var source = new BackfillChecks();
                source.target = new HistoryTarget(new VerifiedChatTitle(identity, "合成"),new IntPtr(17),grant.Token,()=>true);
                var bridge = new MemoryBridge(path);
                int events = 0;
                bridge.Merged += (turn,result) => events++;
                uint sample = 10;
                var gate = new DesktopGate(()=>sample);
                var day = DateTimeOffset.UtcNow.AddDays(-4);
                Func<int,Observation> row = index => new Observation(Direction.Peer,"同文",nativeId:index.ToString(),time:day.AddHours(index));
                var first = new[]{row(4),row(5),row(6)};
                var second = new[]{row(2),row(3),row(4)};
                var third = new[]{row(1),row(2)};
                source.pages = new[]{first,second,third};
                using (var record = new DesktopArchive(path,scope,"demo","合成",true))
                    record.Service.Consent(record.Chat,true,false);
                Func<HistoryView> read = () => {
                    using (var record = new DesktopArchive(path,scope,"demo","合成",false))
                        return record.Service.ReadHistory(record.Chat);
                };
                Func<HistoryRange,HistoryReport> run = range => {
                    source.reads = 0;
                    var action = new HistoryRun(bridge,scope,"demo","合成",read().Revision,source,source.Preview(scope),gate);
                    return action.RunAsync(range,cancel.Token).GetAwaiter().GetResult();
                };
                var count = run(new HistoryRange(4));
                check(count.Added == 4 && count.Pages == 2 && count.Restored && !count.Gap,"page overlap and count");
                check(read().Messages.Select(message=>message.NativeId).SequenceEqual(new[]{"3","4","5","6"}),"ordered count");
                var dated = run(new HistoryRange(day.AddHours(1),day.AddHours(5)));
                check(dated.Added == 2 && dated.Reason == HistoryStop.Boundary && read().Messages.Length == 6,"dates");
                check(read().Messages.All(message=>message.Origin == Capture.History) && events == 0,"no live publication");
                var stalled = run(new HistoryRange(100));
                check(stalled.Pages == 2 && stalled.Added == 0 && stalled.Reason == HistoryStop.Unchanged,"two empty increments");
                using (gate.TryEnter(DesktopPriority.Managed,session.Token))
                    check(run(new HistoryRange(5)).Reason == HistoryStop.Busy && source.reads == 0,"busy");
                source.duringRead = ()=>sample++;
                check(run(new HistoryRange(5)).Reason == HistoryStop.Cancelled && gate.Idle && source.restored == 3,"user takeover");
                source.duringRead = ()=>gate.TryEnter(DesktopPriority.Confirm,session.Token);
                check(run(new HistoryRange(5)).Reason == HistoryStop.Cancelled && gate.Idle && source.restored == 3,"priority yield");
                source.duringRead = null;
                source.gap = true;
                check(run(new HistoryRange(5)).Reason == HistoryStop.Gap && read().HasGap,"reported gap");
                var before = read().Revision;
                using (var temporary = new CancellationTokenSource())
                {
                    var original = source.target;
                    source.target = new HistoryTarget(original.Title, original.Window, temporary.Token, () => true);
                    source.duringRead = temporary.Cancel;
                    source.gap = false;
                    source.pages = new[]{new[]{row(0),row(1)}};
                    check(run(new HistoryRange(5)).Reason == HistoryStop.Cancelled && read().Revision == before &&
                        source.restored == 4 && gate.Idle,"revoked page discarded");
                    check(run(new HistoryRange(5)).Reason == HistoryStop.Denied && source.reads == 0,"revoked preview blocked");
                    source.target = original;
                }
                source.duringRead = cancel.Cancel;
                check(run(new HistoryRange(5)).Reason == HistoryStop.Cancelled && source.ended == 8 && gate.Idle,"cancelled");
                grant.Cancel();
                check(!source.target.Valid(scope,"demo","合成"),"revoked proof");
            }
        }
    }
}
#endif
