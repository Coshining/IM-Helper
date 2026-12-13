using System;
using System.Linq;
using IMHelper.Moments;

static partial class Checks
{
    static void Reports(string root)
    {
        var book = Seed();
        var rules = book.Rules;
        rules.Notify = rules.Daily = rules.Analyze = true;
        rules.SilentDaily = false;
        book.Configure(rules, Start);
        const string need = "求推荐门店收银系统";
        foreach (string prefix in new[] { "帮朋友问", "转发", "已经买好了", "不需要了", "已购", "已解决" })
            Check(Analysis.Read(prefix + need, rules.Words).Level == Intent.未见需求, "例外");
        Check(Analysis.Read("", rules.Words).Level == Intent.信息不足, "纯图片");
        Check(Analysis.Read("新店试营业", rules.Words).Level == Intent.可能相关, "弱证据");
        var analysis = Analysis.Read(need, rules.Words);
        Check(analysis.Level == Intent.明确需求 && analysis.Evidence == need && analysis.Comments.Length == 2, "评论证据");
        var cutoff = Start.AddMinutes(3);
        var scan = new Round(book, cutoff);
        var hit = new Entry(cutoff, "林", need, "刚刚", stable: "a");
        scan.Page(new[] { hit, new Entry(cutoff, "林", "旧动态", "5分钟前") });
        scan.Apply(book);
        var post = book.Posts.Single();
        Check(post.Draft(book, "李", true, true, true) == "" && post.Draft(book, "李", false, true, false) == "" &&
            post.Draft(book, "李", false, false, true) == "" && post.Draft(book, "林", false, true, true) != "", "单次私聊");
        Check(book.TakeNotice(cutoff) != null && book.TakeNotice(cutoff.AddMinutes(16)) == null, "提醒一次");
        post.Remind = cutoff.AddMinutes(15);
        Check(book.TakeNotice(cutoff.AddMinutes(10)) == null && book.TakeNotice(post.Remind) != null, "稍后提醒");
        scan = new Round(book, cutoff.AddMinutes(1));
        scan.Page(new[] { new Entry(cutoff, "林", "", "刚刚", "图片"), hit });
        scan.Apply(book);
        book.Record(cutoff.AddHours(1), false);
        using (var vault = new Vault(root, "模拟甲"))
        {
            vault.Write(book);
            book = vault.Read();
            DateTime tomorrow = cutoff.AddDays(1);
            Check(book.Advance(tomorrow) && book.Editions.Count == 2 && book.Editions.All(item => item.Items(book).Length == 1), "补生成归期");
            Check(book.Editions[0].Summary(book).Contains("缺口") && book.Editions[1].Summary(book).Contains("明确需求 1"), "覆盖和数量");
            Check(book.TakeNotice(tomorrow) != null, "补生成提醒");
            vault.Write(book);
            book = vault.Read();
            Check(!book.Advance(tomorrow) && book.TakeNotice(tomorrow.AddMinutes(20)) == null, "重启不重报");
            post = book.Posts.Last();
            book.Posts.Remove(post);
            Check(!book.Editions.Last().Items(book).Any() && post.Draft(book, "林", false, true, true) == "", "删除失效");
            Check(book.Advance(tomorrow.AddDays(7)) && book.Posts.Count == 0, "过期");
            vault.Write(new Book());
        }
    }
}
