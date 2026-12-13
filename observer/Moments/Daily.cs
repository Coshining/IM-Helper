using System;
using System.Collections.Generic;
using System.Linq;

namespace IMHelper.Moments
{
    [Serializable]
    internal sealed class Checkpoint
    {
        internal DateTime At;
        internal bool Complete;
    }

    [Serializable]
    internal sealed class Edition
    {
        internal DateTime From, End;
        internal bool Notified;

        internal Post[] Items(Book book)
        {
            return book.Posts.Where(item => item.First > From && item.First <= End)
                .OrderByDescending(item => item.Level(book.Rules)).ThenByDescending(item => item.First).ToArray();
        }

        internal string Summary(Book book)
        {
            var rows = Items(book);
            int done = rows.Count(row => row.Done || row.Ignored);
            var checks = book.Checks.Where(point => point.At > From && point.At <= End).ToList();
            var ok = checks.Where(point => point.Complete).Select(point => point.At).ToList();
            var times = new[] { From }.Concat(ok).Concat(new[] { End }).ToArray();
            bool gap = ok.Count == 0 || checks.Count != ok.Count ||
                times.Zip(times.Skip(1), (first, last) => (last - first).TotalMinutes).Any(span => span > book.Rules.Interval + 1);
            string coverage = ok.Count == 0 ? "无完整检查" : "完整检查 " + ok.First().ToString("MM-dd HH:mm") +
                " 至 " + ok.Last().ToString("MM-dd HH:mm") + "（" + ok.Count + " 次）";
            return String.Format("新增 {0}　明确需求 {1}　待跟进 {2}　已处理 {3}\r\n{4} · {5}", rows.Length,
                book.Rules.Analyze ? rows.Count(row => row.Level(book.Rules) == Intent.明确需求).ToString() : "未分析",
                rows.Length - done, done, coverage, gap ? "存在覆盖缺口" : "定时检查正常");
        }

        public override string ToString() { return End.ToString("yyyy-MM-dd HH:mm"); }
    }

    internal sealed partial class Book
    {
        internal List<Checkpoint> Checks = new List<Checkpoint>();
        internal List<Edition> Editions = new List<Edition>();
        DateTime next, since, notice;

        internal void Record(DateTime time, bool success)
        {
            Checks.Add(new Checkpoint { At = time, Complete = success });
        }

        internal void Configure(Rules rules, DateTime now)
        {
            Rules = rules;
            if (!rules.Enabled)
            {
                Posts.Clear(); Marks.Clear(); Checks.Clear(); Anchor = "";
                Status = "未开启"; Complete = LastTry = notice = default(DateTime);
            }
            if (!rules.Enabled || !rules.Daily)
            {
                Editions.Clear(); next = since = default(DateTime);
            }
            else
            {
                if (since == default(DateTime)) since = now.AddTicks(-1);
                next = since.Date.AddMinutes(rules.Cutoff);
                if (next <= since || Editions.Any(item => item.End.Date == next.Date)) next = next.AddDays(1);
            }
            foreach (var post in Posts)
            {
                post.Reason = rules.Reason(post.Author, post.Body);
                if (!rules.Analyze) { post.Correction = null; post.Skip = false; }
            }
            Posts.RemoveAll(post => post.Reason == null);
        }

        internal bool Advance(DateTime now)
        {
            if (!Rules.Enabled) return false;
            DateTime expire = now.AddDays(-7);
            int removed = Posts.RemoveAll(item => item.First <= expire) + Marks.RemoveAll(item => item.First <= expire && item.Key != Anchor)
                + Checks.RemoveAll(item => item.At <= expire) + Editions.RemoveAll(item => item.End <= expire);
            bool changed = removed > 0;
            if (!Rules.Daily || next == default(DateTime)) return changed;
            if (next <= expire)
            {
                next = expire.Date.AddMinutes(Rules.Cutoff);
                if (next <= expire) next = next.AddDays(1);
                since = next.AddDays(-1);
            }
            while (next <= now)
            {
                Editions.Insert(0, new Edition { From = since, End = next, Notified = Rules.SilentDaily });
                since = next; next = next.AddDays(1); changed = true;
            }
            return changed;
        }

        internal string TakeNotice(DateTime now)
        {
            int minute = now.Hour * 60 + now.Minute;
            bool allowed = Rules.From < Rules.Until ? minute >= Rules.From && minute < Rules.Until :
                minute >= Rules.From || minute < Rules.Until;
            if (!Rules.Enabled || !Rules.Notify || !allowed || now < notice.AddMinutes(Rules.Cooldown)) return null;
            var hits = Posts.Where(item => item.Verified && !item.Done && !item.Ignored &&
                (item.Remind == default(DateTime) ? !item.Notified && !item.Read : item.Remind <= now)).ToArray();
            var reports = Editions.Where(item => !Rules.SilentDaily && !item.Notified).ToArray();
            if (hits.Length == 0 && reports.Length == 0) return null;
            foreach (var hit in hits) { hit.Notified = true; hit.Remind = default(DateTime); }
            foreach (var report in reports) report.Notified = true;
            notice = now;
            return String.Format("待查看动态 {0} 条，日报 {1} 期", hits.Length, reports.Length);
        }
    }
}
