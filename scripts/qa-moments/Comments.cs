using System;
using System.Linq;
using System.Windows.Forms;
using IMHelper.Moments;

public static partial class Replay
{
    static void Classify(string name, string body, Intent expected, string evidence, bool comments)
    {
        var result = Analysis.Read(body, Enabled().Words);
        Check("T24." + name, result.Level == expected && result.Evidence == evidence && body.Contains(evidence) &&
            !String.IsNullOrWhiteSpace(result.Reason) && !String.IsNullOrWhiteSpace(result.Next) &&
            (!comments || (result.Comments.Length >= 1 && result.Comments.Length <= 2 &&
                result.Comments.All(text => !String.IsNullOrWhiteSpace(text) && text.Length <= 50 &&
                    !text.Contains(result.Level.ToString()) && !text.Contains(result.Reason)))),
            "expected=" + expected + " actual=" + result.Level + " evidence=" + result.Evidence + " comments=" + result.Comments.Length);
    }

    static void IntentCases()
    {
        Classify("buy", "准备开业。求推荐门店收银系统！", Intent.明确需求, "求推荐门店收银系统！", true);
        Classify("open", "周六新店试营业。", Intent.可能相关, "周六新店试营业。", true);
        Classify("paid", "已购收银系统。", Intent.未见需求, "已购收银系统。", false);
        Classify("no", "暂不需要收银系统。", Intent.未见需求, "暂不需要收银系统。", false);
        Classify("forward", "转发：求推荐收银系统。", Intent.未见需求, "转发：求推荐收银系统。", false);
        Classify("proxy", "替同事打听：求推荐门店收银系统。", Intent.未见需求, "替同事打听：求推荐门店收银系统。", false);
        Classify("resolved", "求推荐收银系统。后来买好了，谢谢。", Intent.未见需求, "后来买好了，谢谢。", false);
        var image = Cell.Parse(Noon, "甲 包含3张图片 刚刚", "甲", "image");
        var book = Start(Noon);
        Scan(book, Noon.AddMinutes(1), image, Base);
        var post = book.Posts.Single();
        Check("T24.image", post.Body == "" && post.Media == "包含3张图片" && post.Level(book.Rules) == Intent.信息不足 &&
            post.Comments(book.Rules).Length == 0);
    }

    static void Copy()
    {
        var book = Start(Noon);
        Scan(book, Noon.AddMinutes(1), Item("public"), Base);
        var post = book.Posts.Single();
        var page = new MomentsPanel(book);
        page.Select(post);
        string first = page.Comment.Text;
        page.Press("改写");
        Check("T24.rewrite", page.Details.Contains("证据：" + post.Body) && !page.Comment.ReadOnly &&
            first != page.Comment.Text && post.Comments(book.Rules).Contains(page.Comment.Text) &&
            Clipboard.Writes.Count == 0 && page.DraftText == "");
        const string edited = "你更看重哪些功能？";
        page.Comment.Text = edited;
        page.Press("复制评论正文");
        Check("T24.copyOnly", Clipboard.Writes.SequenceEqual(new[] { edited }) && page.DraftText == "" &&
            !post.Done && !post.Read && post.Body == "求推荐收银系统");
        post.Skip = true;
        page.Select(post); page.Press("复制评论正文");
        Check("T24.skip", page.Comment.ReadOnly && page.Comment.Text == "" && Clipboard.Writes.Count == 1);
        post.Skip = false;
        book.Rules.Analyze = false;
        page.Select(post);
        Check("T24.disabled", page.Comment.ReadOnly && page.Comment.Text == "" && !post.Level(book.Rules).HasValue);
        book.Rules.Analyze = true;
        page.Select(post);
        book.Posts.Remove(post);
        page.Press("复制评论正文");
        Check("T24.deleted", Clipboard.Writes.Count == 1);
    }
}
