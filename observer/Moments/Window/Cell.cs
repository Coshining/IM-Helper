using System;
using System.Text.RegularExpressions;

namespace IMHelper.Moments
{
    internal static class Cell
    {
        static readonly Regex Footer = new Regex(@"(?:^|\s+)(?:(包含\d+张图片|视频)\s+)?(刚刚|\d{1,4}(?:分钟|小时|天)前|(?:今天|昨天|前天|\d{4}-\d{1,2}-\d{1,2}|\d{4}年\d{1,2}月\d{1,2}日)(?: \d{1,2}:\d{2})?)$", RegexOptions.None, TimeSpan.FromMilliseconds(100));

        internal static Entry Parse(DateTime now, string name, string author, string stable)
        {
            if (String.IsNullOrWhiteSpace(author) || name.Length > 16000) throw new FormatException();
            string text = name.Trim();
            var footer = Footer.Match(text);
            if (!footer.Success) throw new FormatException();
            string body = text.Substring(0, footer.Index).Trim();
            if (body == author || (body.StartsWith(author, StringComparison.Ordinal) && Char.IsWhiteSpace(body[author.Length])))
                body = body.Substring(author.Length).Trim();
            if (body.Contains("\n评论") || body.EndsWith("全文") || body.EndsWith("…")) throw new FormatException();
            return new Entry(now, author, body, footer.Groups[2].Value, footer.Groups[1].Value, stable);
        }
    }
}
