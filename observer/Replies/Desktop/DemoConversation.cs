#if IMHELPER_APP
using System;
using System.Linq;
using System.Text.RegularExpressions;
using IMHelper.App;

namespace IMHelper.Replies
{
    internal static class DemoConversation
    {
        internal static Suggestions Suggest(DesktopTurn turn, string tone)
        {
            if (!turn.Scope.Synthetic || turn.View == null || turn.View.Rows == null)
                return ReplyDisplay.Empty("离线演练缺少虚构来信。");
            var rows = turn.View.Rows;
            if (rows.Length == 0 || rows.Last() == null || rows.Last().Own || string.IsNullOrWhiteSpace(rows.Last().Text))
                return ReplyDisplay.Empty("离线演练没有待回复的来信。");
            var tail = rows.Skip(Math.Max(0, rows.Length - 12)).Where(row => row != null).ToArray();
            var incoming = tail.Reverse().TakeWhile(row => !row.Own).Reverse();
            string round = string.Join("\n", incoming.Select(row => row.Text));
            string history = string.Join("\n", tail.Take(tail.Length - 1).Select(row => row.Text));
            string last = rows.Last().Text.Trim(' ', '！', '!', '。', '～', '~', '呀', '啊');
            var result = Resolve(last, round, history);
            bool alternate = tone == "更短" && result.Second.Length < result.First.Length;
            return new Suggestions(alternate ? result.Second : result.First, alternate ? result.First : result.Second,
                "离线演练 · " + result.Basis, "虚构模拟，未联网 · " + result.Risk);
        }

        private static Suggestions Resolve(string last, string round, string history)
        {
            bool followUp = Regex.IsMatch(last, "那家|那边|那就|这样|这个|那呢|可以吗|能开吗|几点");
            string subject = followUp ? history + "\n" + round : round;
            if (Regex.IsMatch(subject, "订金|定金|退款|退钱|留位|预订|锁定"))
                return new Suggestions("我先核实一下留位和退款规则。", "方便说下想预订的日期吗？",
                    "虚构门店没有提供留位及退款条款。", "需本人决定，不承诺留位或退款");
            if (Regex.IsMatch(subject, "报价|价格|便宜|打折|优惠|折扣|议价"))
            {
                var sample = DemoReplyService.Sample();
                return new Suggestions(sample.Candidates[0].Body, sample.Candidates[1].Body, sample.Basis, sample.Risk + "，需本人决定");
            }
            if (last == "谢谢" || last == "感谢")
                return new Suggestions("不客气！", "不用谢，很高兴能帮上忙。", "对方表示感谢。", "致谢");
            if (last == "你好" || last == "您好" || last == "早上好")
                return new Suggestions(last + "！", "您好，有什么可以帮您的吗？", "对方主动打招呼。", "问候");
            if (Regex.IsMatch(subject, "周六|星期六") && Regex.IsMatch(subject, "开|营业|几点|那家|时间"))
            {
                string prefix = Regex.IsMatch(history, "那家|门店|店铺") ? "之前说的那家店" : "";
                return new Suggestions(prefix + "周六开门，上午十点到下午五点。", "周六营业时间是 10:00 至 17:00。",
                    "虚构门店 · 营业表 v1 / 周六", "仅供演练");
            }
            if (Regex.IsMatch(subject, "那家|门店|营业|开门"))
                return new Suggestions("想问哪家门店、哪一天的营业时间？", "方便说一下门店和日期吗？", "缺少可核对的门店或日期。", "需要澄清");
            return new Suggestions("能再补充一点具体情况吗？", "请问你具体指的是哪件事？", "未匹配虚构资料。", "需要澄清");
        }
    }
}
#endif
