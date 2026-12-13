using System;
using System.Linq;
using IMHelper.Moments;

public static partial class Replay
{
    static void Increment()
    {
        var disabled = new Book();
        Scan(disabled, Noon, Base);
        Check("T16.defaults", !disabled.Rules.Enabled && disabled.Rules.Interval == 15 && disabled.Anchor == "");
        var book = Start(Noon);
        Check("T16.base", book.Anchor != "" && book.Complete == Noon && book.Posts.Count == 0 && book.TakeNotice(Noon) == null);
        var time = Noon.AddMinutes(15);
        var word = Item("hit", "门店收银", "丙");
        Scan(book, time, word, Item("person", "天气晴"), Item("excluded", "收银", "乙"),
            Item("blocked", "收银广告"), Item("miss", "下雨", "丙"), Base);
        Check("T16.filters", book.Posts.Count == 2 && book.Posts.All(post => post.Verified) &&
            book.Posts.Select(post => post.Body).SequenceEqual(new[] { "门店收银", "天气晴" }));
        var notice = book.TakeNotice(time);
        Check("T16.once", notice == "待查看动态 2 条，日报 0 期", notice);
        book = Restart(book, "increment");
        Scan(book, time.AddHours(1), word);
        Check("T16.reopen", book.Posts.Count == 2 && book.Posts.All(post => post.Notified) &&
            book.TakeNotice(time.AddHours(1)) == null && book.Complete == time.AddHours(1));
        var both = Enabled(); both.Both = true;
        book = Start(Noon, both);
        Scan(book, time, word, Item("fan", "旅行"), Item("both"), Base);
        Check("T16.and", book.Posts.Count == 1 && book.Posts[0].Reason.Contains("关注的人 · 关键词：收银"));
    }

    static void Gap()
    {
        var book = Start(Noon);
        var anchor = book.Anchor;
        var first = Noon.AddMinutes(15);
        var head = Item("head"); var tail = Item("tail", "新店");
        var broken = new Round(book, first);
        broken.Page(new[] { head, tail });
        broken.Page(new[] { Base });
        broken.Apply(book);
        Check("T16.gap", !broken.Complete && book.Status.Contains("缺页") && book.Anchor == anchor &&
            book.Complete == Noon && book.Posts.Count == 2 && book.Posts.All(post => !post.Verified) &&
            book.TakeNotice(first) == null, book.Status);
        book = Restart(book, "gap");
        var later = first.AddMinutes(15);
        var recovered = new Round(book, later);
        recovered.Page(new[] { head, tail });
        recovered.Page(new[] { tail, Base });
        recovered.Apply(book);
        Check("T16.overlap", recovered.Complete && book.Anchor != anchor && book.Posts.Count == 2 &&
            book.Posts.All(post => post.First == first && post.Verified) && book.TakeNotice(later) == "待查看动态 2 条，日报 0 期");
        var partial = new Round(book, later.AddMinutes(15));
        for (int index = 0; index < 6; index++)
            partial.Page(new[] { Item("next" + index), Item("next" + (index + 1)) });
        partial.Apply(book);
        Check("T16.five", partial.Pages == 5 && book.Status.Contains("覆盖缺口") && book.Complete == later &&
            book.TakeNotice(later.AddMinutes(15)) == null, book.Status);
    }

    static void Repeat()
    {
        var book = Start(Noon);
        var first = Noon.AddMinutes(15);
        Scan(book, first, new Entry(first, "甲", "新 店", "刚刚"), Base);
        var noticed = book.TakeNotice(first);
        book = Restart(book, "relative");
        Scan(book, first.AddMinutes(61), new Entry(first.AddMinutes(61), "甲", "新店", "1小时前"), Base);
        Check("T16.relative", noticed != null && book.Posts.Count == 1 && book.Complete == first.AddMinutes(61) &&
            book.TakeNotice(first.AddMinutes(61)) == null);
        book = Start(Noon);
        Scan(book, first, Item("one"), Item("two"), Base);
        Check("T16.distinctIds", book.Posts.Count == 2);
        book = Start(Noon);
        Scan(book, first, Item("same"), Item("same"), Base);
        var alert = book.TakeNotice(first);
        Check("T16.sameId", book.Posts.Count <= 1 && (alert == null || alert == "待查看动态 1 条，日报 0 期"),
            "expected<=1 actual=" + book.Posts.Count + " " + alert);
    }
}
