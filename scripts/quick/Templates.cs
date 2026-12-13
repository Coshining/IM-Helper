using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Quick
{
    internal sealed class Conversation
    {
        internal readonly string Name;
        internal readonly List<HistoryItem> History = new List<HistoryItem>();
        internal string Message = String.Empty;
        internal string Notes = String.Empty;
        internal readonly string[] Replies = { "", "" };
        internal readonly string[] Sources = { "本地模板", "本地模板" };
        internal readonly int[] Variants = { 0, 1 };
        internal int Tone = 0;

        internal Conversation(string name) { Name = name; }
        public override string ToString() { return Name; }

        internal void Generate()
        {
            for (int index = 0; index < 2; index++)
            {
                Variants[index] = index;
                Local(index);
            }
        }

        internal void Local(int index)
        {
            Replies[index] = Templates.Make(Message, Tone, Variants[index]);
            Sources[index] = "本地模板";
        }

        internal void Next(int index)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                Variants[index] = (Variants[index] + 1) % 4;
                Local(index);
                if (Replies[index] != Replies[1 - index]) break;
            }
        }

        internal void Remember(string body)
        {
            if (String.IsNullOrWhiteSpace(Message) || String.IsNullOrWhiteSpace(body)) return;
            if (History.Count != 0 && History[0].Body == body && History[0].Message == Message) return;
            History.Insert(0, new HistoryItem(Message, body));
            if (History.Count > 30) History.RemoveAt(30);
        }

        internal string RecentHistory()
        {
            var lines = new List<string>();
            for (int index = Math.Min(History.Count, 3) - 1; index >= 0; index--)
            {
                var item = History[index];
                lines.Add("来信：" + Brief(item.Message) + "\n已复制草稿（不代表已发送）：" + Brief(item.Body));
            }
            return String.Join("\n\n", lines);
        }

        private static string Brief(string text)
        {
            string line = Regex.Replace(text, @"\s+", " ").Trim();
            if (line.Length <= 100) return line;
            return line.Substring(0, Char.IsHighSurrogate(line[99]) ? 99 : 100) + "…";
        }
    }

    internal sealed class HistoryItem
    {
        internal readonly string Message, Body;
        internal HistoryItem(string message, string body) { Message = message; Body = body; }
        public override string ToString() { return Message.Replace('\r', ' ').Replace('\n', ' '); }
    }

    internal static class Templates
    {
        internal static readonly string[] Tones = { "自然", "简短", "正式" };

        internal static bool Important(string text)
        {
            return Regex.IsMatch(text, @"付款|收款|转账|金额|订金|定金|借钱|报价|价格|多少钱|优惠|折扣|退款|赔偿|合同|签署|签字|协议|发货|交付|交期|保证|承诺|同意|授权|批准|确认订单|辞职|离职|分手|密码|验证码|身份证|银行卡|投诉|法律|起诉|医疗|\d\s*[元万块]|[¥￥]");
        }

        internal static string Make(string message, int tone, int variant)
        {
            if (String.IsNullOrWhiteSpace(message)) return "";
            string[] options = Options(message.Trim());
            string reply = options[variant];
            if (tone == 1) return reply;
            if (tone == 2) return "您好，" + reply.Replace("你", "您");
            return new[] { "收到，", "我想问一下，", "好的，", "想跟你确认一下，" }[variant] + reply;
        }

        private static string[] Options(string text)
        {
            if (Regex.IsMatch(text, "验证码|密码|身份证|银行卡"))
                return new[] { "这些信息不方便发在聊天里。", "有官方渠道可以办理吗？", "我先独立核实一下。", "这一步可否改由本人操作？" };
            if (Regex.IsMatch(text, "报价|价格|多少钱|优惠|折扣"))
                return new[] { "价格我先核算一下，再给你答复。", "方便说下预算和数量吗？", "优惠幅度还要再核对。", "这次的报价范围有变化吗？" };
            if (Regex.IsMatch(text, "退款|投诉|赔偿|不满意"))
                return new[] { "很抱歉给你添麻烦了，我先了解经过。", "具体是哪个环节出了问题？", "我先核对记录，再沟通处理办法。", "你希望优先解决哪一点？" };
            if (Important(text))
                return new[] { "这件事需要先核实，暂时不能确认。", "能把具体条件列一下吗？", "我先了解清楚，再做决定。", "最晚什么时候需要答复？" };
            if (Regex.IsMatch(text, "开个?会|会议|见面|有空|几点|方便吗|吃饭|约个|碰面"))
            {
                string time = Regex.Match(text, @"(?:今天|明天|后天|周[一二三四五六日天])?(?:上午|下午|晚上|中午)?[一二三四五六七八九十两\d]{1,3}(?:点半?|[:：]\d\d)").Value;
                return new[] { time + "我先看下日程，再跟你确认。", "预计需要多长时间？", "我核对下时间，稍后回你。", "除了这个时间，还有其他时段吗？" };
            }
            if (Regex.IsMatch(text, "进度|进展|催|着急|多久|什么时候|好了吗"))
                return new[] { "我先核对下进度，再给你准确时间。", "你最急着用哪一部分？", "我先看看还有哪些环节没完成。", "你那边最晚什么时候需要？" };
            if (Regex.IsMatch(text, "文件|资料|文档|附件|发我|方案"))
                return new[] { "我先确认一下版本。", "你需要原件还是整理版？", "我核对下资料是否齐全。", "有指定的格式吗？" };
            if (Regex.IsMatch(text, "谢谢|感谢|辛苦"))
                return new[] { "不客气！", "还有什么需要一起看的吗？", "能帮上忙就好。", "还有遗漏的地方吗？" };
            if (Regex.IsMatch(text, "你好|您好|在吗|早上好|嗨"))
                return new[] { "我在，直接说就好。", "有什么我能帮忙的？", "你好呀！", "现在聊方便吗？" };
            string topic = Regex.Split(text, "[，。！？、,!?\\r\\n]")[0].Trim();
            if (topic.Length > 14 || topic.Length == 0) topic = "这件事";
            else topic = "「" + topic + "」";
            return new[] { "关于" + topic + "，我先理一下思路。", "关于" + topic + "，你最关心哪一点？", "我再想想" + topic + "，稍后跟你聊。", "你希望我怎么配合？" };
        }
    }
}
