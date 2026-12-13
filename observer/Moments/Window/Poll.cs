using System;
using System.Diagnostics;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Moments
{
    internal interface IFeedWindow
    {
        void Prepare(bool allowActions, Action check);
        Entry[] Read();
        bool Next();
        void Release();
    }

    internal sealed class Waiting : Exception
    {
        internal Waiting(string reason) : base(reason) { }
    }

    internal sealed class Poll
    {
        readonly DesktopGate gate;
        readonly CancellationToken stop;
        readonly bool idle;
        readonly Round round;
        internal string Failure { get; private set; }

        internal Poll(DesktopGate gate, CancellationToken stop, Book book, DateTime now)
        {
            this.gate = gate; this.stop = stop; idle = book.Rules.Idle;
            round = new Round(book, now);
        }

        internal void Run(IFeedWindow window)
        {
            var watch = Stopwatch.StartNew();
            using (var lease = gate.TryEnter(DesktopPriority.Moments, stop, true))
            {
                if (lease == null) { Failure = "等待空闲 30 秒及桌面操作结束"; return; }
                Action check = () => {
                    if (!lease.Valid) throw new Waiting("已让出桌面");
                    if (watch.ElapsedMilliseconds >= 20000) throw new Waiting("达到 20 秒上限");
                };
                try
                {
                    check();
                    window.Prepare(idle, check);
                    do
                    {
                        check();
                        Entry[] rows = window.Read();
                        check();
                        if (!round.Page(rows)) break;
                        check();
                    } while (idle && window.Next());
                    check();
                    window.Release();
                    check();
                }
                catch (Waiting reason) { Failure = reason.Message; }
                catch (FormatException) { Failure = "作者、内容或时间格式不明确"; }
                catch (Exception) { Failure = "可见控件失效或未适配"; }
            }
        }

        internal void Apply(Book book) { round.Apply(book, Failure); }
    }
}
