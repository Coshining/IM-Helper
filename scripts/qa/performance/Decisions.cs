using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using IMHelper.Decisions;

internal static class Timing
{
    private static long start, finish;
    private static Guid item;
    internal static byte[] ForFixture(byte[] data, byte[] entropy)
    {
        if (entropy == null) throw new InvalidOperationException();
        return data;
    }
    internal static void Review(Assessment assessment)
    {
        if (assessment.Level != Risk.Personal) throw new InvalidOperationException("expected personal");
        start = Stopwatch.GetTimestamp();
    }
    private static void Notify(Notice notice)
    {
        finish = Stopwatch.GetTimestamp();
        item = notice.Item;
    }
    private static Stamp Target(int index, int round)
    {
        return new Stamp("bench","chat" + index,round,round,index,1,1);
    }
    private static Incoming Message(int position)
    {
        return new Incoming { Origin = Origin.Live, WholeRound = "refund", ReceivedUtc = DateTime.UtcNow,
            Matter = "case" + position, SourcePlugin = "fixture", SourcePosition = position };
    }
    private static void Measure(DecisionEngine engine, Samples samples, int round)
    {
        double worst = 0;
        bool all = true;
        for (int index=1; index<=3; index++)
        {
            int position = 2*round;
            var target = Target(index,position);
            start = finish = 0;
            item = Guid.Empty;
            bool accepted = engine.Observe(target,Message(position));
            var entry = engine.Inbox().SingleOrDefault(row => row.Id == item);
            bool ok = accepted && entry != null && entry.Target.Matches(target) && entry.SourcePosition == position &&
                start > 0 && finish >= start;
            double elapsed = (finish-start)*1000.0/Stopwatch.Frequency;
            samples.Add("risk" + index,round,elapsed,ok,1000,"position=" + position + " id=" + item);
            worst = Math.Max(worst,elapsed);
            all &= ok;
        }
        samples.Add("risk",round,worst,all,1000,"threeSequentialChats");
        var watch = Stopwatch.StartNew();
        engine.StopAll(Pause.Global);
        watch.Stop();
        int admitted = 0;
        for (int index=1; index<=3; index++)
            if (engine.Observe(Target(index,2*round+1),Message(2*round+1))) admitted++;
        engine.Resume();
        int rows = engine.Inbox().Length;
        samples.Add("enginePause",round,watch.Elapsed.TotalMilliseconds,admitted==0 && rows==3*round,0,
            "admitted=" + admitted + " rows=" + rows);
    }
    private static int Main(string[] args)
    {
        try
        {
            int count = Int32.Parse(args[1]);
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"synthetic");
            using (var samples = new Samples(args[0]))
            using (var host = new IMHelper.App.DesktopHost())
            using (var engine = new DecisionEngine(root,"bench",new SystemClock()))
            {
                engine.Notification += Notify;
                for (int round=1; round<=count; round++)
                {
                    host.Measure(samples,round);
                    Measure(engine,samples,round);
                }
            }
            using (var reopened = new DecisionEngine(root,"bench",new SystemClock()))
            {
                var rows = reopened.Inbox();
                Console.WriteLine("reopened=" + rows.Length);
                if (rows.Length != 3*count || rows.Select(row => row.Id).Distinct().Count() != 3*count) return 1;
                for (int index=1; index<=3; index++)
                    for (int round=1; round<=count; round++)
                        if (!rows.Any(row => row.Target.Matches(Target(index,2*round)) && row.SourcePosition == 2*round)) return 1;
            }
            return 0;
        }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }
}
