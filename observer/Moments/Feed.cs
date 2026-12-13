using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IMHelper.Moments
{
    internal sealed class Entry
    {
        internal readonly string Id, Author, Body, Media, Stamp, Fingerprint;
        internal readonly DateTime Start, End;

        internal Entry(DateTime now, string author, string body, string stamp, string media = "", string stable = "")
        {
            Author = author.Trim(); Body = body.Trim(); Stamp = stamp.Trim(); Media = media;
            if (Author.Length == 0 || (Body.Length == 0 && Media.Length == 0)) throw new FormatException();
            Id = stable == "" ? "" : Vault.Hash(stable);
            Fingerprint = Vault.Hash(Author + "\0" + Regex.Replace(Body.Normalize(), @"\s+", "") + "\0" + Media);
            Match relative = Regex.Match(Stamp, @"^(\d{1,4})(分钟|小时|天)前$");
            if (relative.Success || Stamp == "刚刚")
            {
                int width = !relative.Success || relative.Groups[2].Value == "分钟" ? 1 :
                    relative.Groups[2].Value == "小时" ? 60 : 1440;
                End = now.AddMinutes(relative.Success ? -width * Int32.Parse(relative.Groups[1].Value) : 0);
                Start = End.AddMinutes(-width);
                return;
            }
            string absolute = Regex.Replace(Stamp, "^(今天|昨天|前天)", match =>
                now.Date.AddDays(match.Value == "今天" ? 0 : match.Value == "昨天" ? -1 : -2).ToString("yyyy-MM-dd"));
            string[] formats = { "yyyy-M-d H:mm", "yyyy-M-d", "yyyy年M月d日 H:mm", "yyyy年M月d日" };
            if (!DateTime.TryParseExact(absolute, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out Start))
                throw new FormatException();
            End = absolute.Contains(":") ? Start.AddMinutes(1) : Start.AddDays(1);
        }
    }

    [Serializable]
    internal sealed class Mark
    {
        internal string Key, Stable, Fingerprint, Below;
        internal DateTime First, Start, End;

        internal Mark(Entry row, string below, DateTime now)
        {
            Key = Guid.NewGuid().ToString("N"); Stable = row.Id; Fingerprint = row.Fingerprint;
            Below = below; First = now; Start = row.Start; End = row.End;
        }

        internal bool Matches(Entry row)
        {
            if (Stable != "" && row.Id != "") return Stable == row.Id;
            return Fingerprint == row.Fingerprint && Start <= row.End && row.Start <= End;
        }
    }

    [Serializable]
    internal sealed partial class Post
    {
        internal string Key, Author, Body, Media, Reason, Published;
        internal DateTime First;
        internal bool Verified = false, Read = false, Star = false, Done = false, Ignored = false, Notified = false;
        internal DateTime Remind = default(DateTime);

        internal Post(Mark mark, Entry row, string reason)
        {
            Key = mark.Key; First = mark.First; Author = row.Author; Body = row.Body; Media = row.Media;
            Reason = reason; Published = row.Stamp + "（" + row.Start.ToString("MM-dd HH:mm") +
                " 至 " + row.End.ToString("MM-dd HH:mm") + "）";
        }
    }

    internal sealed class Round
    {
        readonly List<Mark> known;
        readonly List<Mark> fresh = new List<Mark>();
        readonly HashSet<string> confirmed = new HashSet<string>();
        readonly List<Post> hits = new List<Post>();
        readonly Rules rules;
        readonly string anchor;
        readonly DateTime now;
        string head, tail;
        internal bool Complete { get; private set; }
        internal int Pages { get; private set; }
        internal string Reason = "覆盖缺口，未到旧锚点";

        internal Round(Book book, DateTime time)
        {
            now = time; rules = book.Rules; anchor = book.Anchor;
            known = book.Marks.ToList();
        }

        internal bool Page(Entry[] rows)
        {
            if (Complete || Pages == 5 || !rules.Enabled) return false;
            if (rows.Length == 0) { Reason = "没有可核验的动态"; return false; }
            Pages++;
            bool joined = Pages == 1;
            var used = new HashSet<string>();
            for (int index = 0; index < rows.Length; index++)
            {
                Entry row = rows[index];
                string below = index + 1 < rows.Length ? rows[index + 1].Fingerprint : "";
                Mark mark = known.Where(item => !used.Contains(item.Key) && item.Matches(row))
                    .OrderByDescending(item => item.Stable != "" && item.Stable == row.Id)
                    .ThenByDescending(item => below != "" && item.Below == below).FirstOrDefault();
                if (!joined)
                {
                    if (mark == null || !confirmed.Contains(mark.Key)) { Reason = "缺页，未验证重叠区"; return false; }
                    joined = mark.Key == tail;
                }
                if (mark == null)
                {
                    mark = new Mark(row, below, now);
                    fresh.Add(mark);
                    string reason = rules.Reason(row.Author, row.Body);
                    if (anchor != "" && reason != null) hits.Add(new Post(mark, row, reason));
                }
                if (head == null) head = mark.Key;
                used.Add(mark.Key);
                confirmed.Add(mark.Key);
                if (mark.Key == anchor && joined) { Complete = true; return false; }
                if (joined) tail = mark.Key;
            }
            if (!joined) { Reason = "缺页，未验证上屏末条"; return false; }
            if (anchor == "") Complete = true;
            known.AddRange(fresh.Where(item => !known.Contains(item)));
            return !Complete && Pages < 5;
        }

        internal void Apply(Book book, string interruption = null)
        {
            if (rules != book.Rules || !rules.Enabled || book.Anchor != anchor) return;
            book.LastTry = now;
            book.Record(now, Complete && interruption == null);
            book.Marks.AddRange(fresh);
            book.Posts.InsertRange(0, hits);
            if (!Complete || interruption != null)
            {
                book.Status = "未完成 · " + (interruption ?? Reason);
                return;
            }
            book.Anchor = head;
            book.Complete = now;
            book.Status = anchor == "" ? "已建立基线，既有动态不提醒" : "已核对至旧锚点 · " + Pages + " 屏";
            foreach (Post item in book.Posts.Where(item => confirmed.Contains(item.Key))) item.Verified = true;
        }
    }
}
