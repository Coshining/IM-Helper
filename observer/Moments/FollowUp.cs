using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace IMHelper.Moments
{
    internal enum Intent { 信息不足, 未见需求, 可能相关, 明确需求 }

    internal sealed class Analysis
    {
        internal readonly Intent Level;
        internal readonly string Evidence, Reason, Next;
        internal readonly string[] Comments;

        Analysis(Intent level, string evidence, string reason, string next, params string[] comments)
        {
            Level = level; Evidence = evidence; Reason = reason; Next = next; Comments = comments;
        }

        internal static Analysis Read(string body, string[] words)
        {
            var sentences = Regex.Split(body, @"(?<=[。！？!?\n])").Select(line => line.Trim()).ToArray();
            if (Regex.Matches(body, @"[\p{L}\p{N}]").Count < 3)
                return new Analysis(Intent.信息不足, body, "缺少可判断的文字", "等待本人补充");
            string negative = sentences.FirstOrDefault(line => Regex.IsMatch(line,
                "不[太再]?需|不[想用打买求考找换]|没[有需打]|无需|无意|暂不|拒绝|别推荐|不推荐|已.{0,5}(购|买|解决|搞定|找到|选定|订|定好|装好)|转发|转一|代.{0,3}(问|发|求|找)|帮.{0,5}(问|发|转|找|求)|朋友.{0,4}(需要|想买|求推荐)"));
            if (negative != null)
                return new Analysis(Intent.未见需求, negative, "存在否定、已解决或代转表述", "不作本人采购跟进");
            var relevant = sentences.Where(line => words.Any(line.Contains)).ToArray();
            string request = relevant.FirstOrDefault(line => Regex.IsMatch(line,
                "求.{0,4}(推荐|介绍|购|助)|急需|想买|需要|打算买|有没有.{0,8}推荐|想换|正在找|计划采购"));
            if (request != null)
                return new Analysis(Intent.明确需求, request, "业务词与直接求助出现在同一句", "先确认使用场景",
                    "主要想用在哪些场景呀？", "有特别在意的功能吗？");
            string launch = sentences.FirstOrDefault(line => Regex.IsMatch(line, "新店|开业|试营业|开张"));
            if (launch != null)
                return new Analysis(Intent.可能相关, launch, "开店动态不等于采购意愿", "是否要祝贺？",
                    "祝新店一切顺利！", "恭喜，祝生意兴隆！");
            if (relevant.Length > 0)
                return new Analysis(Intent.可能相关, relevant[0], "提及业务词，但未明确求购", "先了解近况");
            return new Analysis(Intent.未见需求, sentences[0], "缺少业务需求证据", "无需跟进");
        }
    }

    internal sealed partial class Post
    {
        internal Intent? Correction = null;
        internal bool Skip = false;
        internal Intent? Level(Rules rules)
        {
            if (!rules.Analyze) return null;
            return Correction ?? Analysis.Read(Body, rules.Words).Level;
        }

        internal string[] Comments(Rules rules)
        {
            return !rules.Analyze || Skip || Ignored ? new string[0] : Analysis.Read(Body, rules.Words).Comments;
        }

        internal string Draft(Book book, string target, bool group, bool confirmed, bool useOnce)
        {
            if (!confirmed || !useOnce || group || String.IsNullOrWhiteSpace(target) || !Verified || Ignored ||
                !book.Rules.Enabled || !book.Posts.Contains(this)) return "";
            return Comments(book.Rules).FirstOrDefault() ?? "看到你的动态了，最近怎么样？";
        }
    }
}
