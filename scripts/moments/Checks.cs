using System;
using System.IO;
using System.Linq;
using System.Text;
using IMHelper.Moments;

static partial class Checks
{
    static int count;
    static readonly DateTime Start = new DateTime(2026, 12, 12, 19, 57, 0);
    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        count++;
    }

    static Book Seed()
    {
        var book = new Book();
        var rules = book.Rules;
        Check(!rules.Enabled && rules.Interval == 15 && rules.Cutoff == 1200, "默认关闭");
        rules.Enabled = true;
        rules.Words = new[] { "收银", "新店" }; rules.Follow = new[] { "林" };
        rules.Exclude = new[] { "王" }; rules.Blocked = new[] { "广告" };
        Check(rules.Reason("王", "收银") == null && rules.Reason("林", "广告") == null, "排除优先");
        rules.Both = true;
        Check(rules.Reason("李", "新店") == null && rules.Reason("林", "无") == null && rules.Reason("林", "新店") != null, "且");
        rules.Both = false;
        var scan = new Round(book, Start);
        scan.Page(new[] { new Entry(Start, "林", "旧动态", "2分钟前") });
        scan.Apply(book);
        Check(book.Posts.Count == 0 && book.Complete == Start, "首次基线");
        return book;
    }

    static void Replay(string root)
    {
        var book = Seed();
        var time = Start.AddMinutes(1);
        var page = new[] { new Entry(time, "林", "新店试营业", "刚刚"), new Entry(time, "王", "收银", "刚刚"),
            new Entry(time, "李", "不存正文", "1分钟前") };
        var scan = new Round(book, time);
        Check(scan.Page(page), "未到锚点");
        scan.Apply(book, "人工输入");
        Check(book.Complete == Start && !book.Posts.Single().Verified && book.Status.Contains("未完成"), "未完成断点");
        using (var vault = new Vault(root, "模拟甲")) vault.Write(book);
        var payload = File.ReadAllBytes(Directory.GetFiles(root,"*.bin").Single());
        Check(!Encoding.UTF8.GetString(payload).Contains("新店试营业"), "加密");
        using (var vault = new Vault(root, "模拟乙")) Check(!vault.Read().Rules.Enabled, "账号隔离");
        using (var vault = new Vault(root, "模拟甲")) book = vault.Read();
        time = time.AddMinutes(1);
        var old = new Entry(time, "林", "旧 动态", "4分钟前");
        scan = new Round(book, time);
        scan.Page(page);
        scan.Page(new[] { old });
        scan.Apply(book);
        Check(book.Complete == Start && book.Status.Contains("缺页"), "未重叠不完成");
        scan = new Round(book, time);
        page[0] = new Entry(time, "林", "新店试营业", "1分钟前");
        scan.Page(page);
        Check(!scan.Page(new[] { page[2], old }) && scan.Complete, "重叠到锚");
        scan.Apply(book);
        Check(book.Posts.Single().Verified && book.Posts[0].First == Start.AddMinutes(1), "首次发现保留");
        scan = new Round(book, time);
        Check(!scan.Page(page) && scan.Complete, "提前停止");
        scan.Apply(book);
        Check(book.Posts.Count == 1, "不重复");
        scan = new Round(book, time);
        for (int index = 0; index < 5; index++)
            Check(scan.Page(page.Skip(1).ToArray()) == (index < 4), "五屏限制");
        scan.Apply(book);
        Check(book.Status.Contains("覆盖缺口"), "缺口不全量");
        using (var vault = new Vault(root, "模拟甲"))
        {
            vault.Write(book);
            vault.Write(new Book());
            Check(!vault.Read().Rules.Enabled, "撤销清除");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Replay(args[0]);
            Reports(args[0]);
            Manual();
            Windows();
            Cleanup(Path.Combine(args[0], "privacy"));
            Console.WriteLine(count);
            return 0;
        }
        catch (Exception failure)
        {
            Console.WriteLine(failure);
            return 1;
        }
    }
}
