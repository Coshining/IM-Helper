using System;
using System.IO;
using System.Linq;
using IMHelper.Moments;

public static partial class Replay
{
    static readonly DateTime Cut = Noon.Date.AddHours(18).AddMinutes(30);

    static Book DailyBook(string account = "A")
    {
        var rules = Enabled();
        rules.Daily = true;
        rules.SilentDaily = false;
        rules.Cutoff = 18 * 60 + 30;
        return Start(Cut.AddMinutes(-15), rules, account);
    }

    static void Offline()
    {
        var book = DailyBook();
        var before = Item("before");
        var edge = Item("edge", "新店开业");
        var late = Item("late", "新店试营业");
        Scan(book, Cut.AddMinutes(-10), before, Base);
        Scan(book, Cut.AddMinutes(-1), before, Base);
        book.Advance(Cut.AddTicks(-1));
        Check("T25.before", book.Editions.Count == 0 && book.Posts.Count == 1);
        Scan(book, Cut, edge, before);
        Scan(book, Cut.AddSeconds(1), late, edge);
        foreach (var post in book.Posts) post.Read = true;
        book.Posts.Single(post => post.First == Cut).Done = true;
        book = Restart(book, "offline");
        var resume = Cut.AddDays(2).AddMinutes(1);
        book.Advance(resume);
        var editions = book.Editions.OrderBy(report => report.End).ToArray();
        Check("T25.catchUp", editions.Select(report => report.End).SequenceEqual(new[] { Cut, Cut.AddDays(1), Cut.AddDays(2) }),
            "editions=" + editions.Length);
        if (editions.Length != 3) return;
        var first = editions[0];
        var summary = first.Summary(book);
        Check("T25.cutoff", first.Items(book).Select(post => post.First).SequenceEqual(new[] { Cut.AddMinutes(-10), Cut }) &&
            editions[1].Items(book).Single().First == Cut.AddSeconds(1) && editions[2].Items(book).Length == 0);
        Check("T25.counts", summary.StartsWith("新增 2　明确需求 1　待跟进 1　已处理 1") &&
            summary.Contains("18:15 至 05-01 18:30") && summary.Contains("定时检查正常"), summary.Replace("\r\n", " "));
        Check("T25.missed", editions[1].Summary(book).Contains("存在覆盖缺口") &&
            editions[2].Summary(book).Contains("无完整检查"));
        string alert = book.TakeNotice(resume);
        Check("T25.batch", alert == "待查看动态 0 条，日报 3 期" && editions.All(report => report.Notified), alert);
        book = Restart(book, "offline");
        book.Advance(resume.AddMinutes(31));
        Check("T25.once", book.Editions.Count == 3 && book.TakeNotice(resume.AddMinutes(31)) == null);
        book.Posts.RemoveAll(post => post.First < Cut);
        book = Restart(book, "offline");
        first = book.Editions.Single(report => report.End == Cut);
        Check("T25.remove", first.Items(book).Single().First == Cut && first.Summary(book).StartsWith("新增 1　明确需求 0　待跟进 0　已处理 1"));
    }

    static void Coverage()
    {
        var book = DailyBook();
        var pending = Item("pending");
        Scan(book, Cut.AddMinutes(-4), pending);
        book.Advance(Cut);
        var report = book.Editions.Single();
        Check("T25.partial", report.Summary(book).Contains("存在覆盖缺口") && book.Complete == Cut.AddMinutes(-15) &&
            !book.Posts.Single().Verified, report.Summary(book).Replace("\r\n", " "));
        Scan(book, Cut.AddMinutes(2), pending, Base);
        book.Advance(Cut.AddDays(1));
        Check("T25.firstSeen", report.Items(book).Single().Verified && report.Items(book).Single().First == Cut.AddMinutes(-4) &&
            book.Editions.Single(item => item.End > Cut).Items(book).Length == 0);
        book = DailyBook();
        book.Rules.SilentDaily = true;
        book.Advance(Cut);
        Check("T25.silent", book.Editions.Count == 1 && book.TakeNotice(Cut) == null);
        book.Configure(Enabled(), Cut);
        book.Advance(Cut.AddDays(1));
        Check("T25.off", book.Editions.Count == 0);
        book = DailyBook();
        Scan(book, Cut.AddMinutes(-1), Item("same"), Item("same"), Base);
        book.Advance(Cut);
        var count = book.Editions.Single().Items(book).Length;
        Check("T25.sameId", count <= 1, "expected<=1 actual=" + count);
    }

    static void Accounts()
    {
        var alpha = DailyBook();
        var beta = DailyBook("B");
        Scan(alpha, Cut, Item("shared", "新店试营业"), Base);
        Scan(beta, Cut, Item("shared", "求推荐收银系统"), Base);
        alpha.Advance(Cut); beta.Advance(Cut);
        alpha.TakeNotice(Cut);
        Restart(alpha, "pair");
        Restart(beta, "pair", "B");
        string folder = Path.Combine(data, "pair");
        bool denied = false;
        using (var file = new Vault(folder, "B"))
        {
            try { file.Write(alpha); }
            catch (InvalidDataException) { denied = true; }
        }
        Check("T25.owner", denied);
        using (var file = new Vault(folder, "A")) alpha = file.Read();
        using (var file = new Vault(folder, "B")) beta = file.Read();
        Check("T25.separate", alpha.Editions.Single().Items(alpha).Single().Body == "新店试营业" &&
            beta.Editions.Single().Items(beta).Single().Body == "求推荐收银系统" &&
            alpha.TakeNotice(Cut.AddMinutes(20)) == null && beta.TakeNotice(Cut) == "待查看动态 1 条，日报 1 期");
        var cleared = new Book();
        cleared.Configure(alpha.Rules, Cut.AddMinutes(1));
        cleared = Restart(cleared, "pair");
        using (var file = new Vault(folder, "B")) beta = file.Read();
        Check("T25.clear", cleared.Editions.Count == 0 && cleared.Posts.Count == 0 && cleared.Anchor == "" &&
            beta.Editions.Single().Items(beta).Single().Body == "求推荐收银系统");
        Scan(cleared, Cut.AddMinutes(2), Item("shared", "新店试营业"), Base);
        Check("T25.rebase", cleared.Anchor != "" && cleared.Posts.Count == 0 && cleared.TakeNotice(Cut.AddMinutes(2)) == null);
    }
}
