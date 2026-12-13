using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;

namespace IMHelper.Learning
{
    internal static partial class Probe
    {
        static ImportRules Rules()
        {
            return new ImportRules { Account = "QAAccount", Self = "Self", Names = new[] { "虚构甲" }, Only = "Peer" };
        }

        static string Row(int minute, bool mine, string body, string id = "", string peer = "Peer")
        {
            var time = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(minute);
            return peer + (mine ? ",Self,true," : "," + peer + ",false,") + time.ToString("s", CultureInfo.InvariantCulture)
                + "Z,private.text," + body + "," + id;
        }

        static HistoryImport Csv(params string[] rows)
        {
            return HistoryImport.Preview(new StringReader(ImportRules.Columns + "\n" + String.Join("\n", rows)), false, Rules());
        }

        static void ImportCases()
        {
            var preview = Csv(Row(2, true, "本方甲", "out"), Row(0, false, "\"对方,甲\""), Row(1, false, "对方乙"),
                Row(3, true, "重复", "out"), Row(4, true, "本方乙"), Row(5, false, "错误").Replace("false", "true"),
                Row(6, true, "反向").Replace("true", "false"), Row(7, false, "不明").Replace(",Peer,", ",Third,"),
                Row(8, false, "前段"), "bad,row", Row(9, true, "后段"), Row(10, false, "无时区").Replace("Z,", ","),
                Row(11, false, "未配"), Row(42, true, "超时"), Row(44, false, "边界"), Row(74, true, "及时"));
            var pairs = preview.Examples;
            Check("T10.roles", pairs.Count == 2 && pairs[0].Source == "3,4,2,6" && pairs[0].Input == "对方,甲\n对方乙"
                && pairs[0].Reply == "本方甲\n本方乙" && pairs[1].Source == "16,17", "sources=" + String.Join(";", pairs.Select(pair => pair.Source)));
            Check("T10.lines", new[] { "5：重复", "7：身份", "8：身份", "9：身份", "11：格式", "13：格式", "14：无配对", "15：无配对" }
                .All(prefix => preview.Issues.Any(issue => issue.StartsWith(prefix))), "issues=" + String.Join(",", preview.Issues.Select(issue => issue.Split('：')[0])));
            var many = Csv(Enumerable.Range(0, 22).Select(index => index == 21 ? "\"broken" : Row(index, false, "预览")).ToArray());
            Check("T10.preview", many.First.Count == 20 && many.Count == 22 && many.Issues.Any(issue => issue.StartsWith("23：格式")),
                "visible=" + many.First.Count + " total=" + many.Count + " badRow=23");
            var mapped = Rules();
            mapped.Mapping = "peer,who,self,at,kind,msg";
            const string line = "{\"peer\":\"Peer\",\"who\":\"Peer\",\"self\":false,\"at\":\"2025-01-01T08:00:00+08:00\",\"kind\":\"private.text\",\"msg\":\"问\"}";
            var json = HistoryImport.Preview(new StringReader("{\n{}\n" + line + "\n" + line.Replace("\"who\":\"Peer\"", "\"who\":\"Self\"")
                .Replace("false", "true").Replace("08:00:00+08:00", "00:01:00Z").Replace("问", "答")), true, mapped);
            Check("T10.jsonl", json.Issues.Count == 2 && json.Issues[0].StartsWith("1：") && json.Issues[1].StartsWith("2：") &&
                json.Examples.Count == 1 && json.Examples[0].Source == "3,4" && json.Examples[0].Reply == "答", "bad=" + json.Issues.Count + " pairs=" + json.Examples.Count);
            FilterCases();
            SplitCases();
        }

        static void FilterCases()
        {
            var denied = new[] { "系统消息", "已撤回", "[图片]", "机器人", "自动回复", "AI草稿", "密钥", "支付", "病历" };
            var blocked = Csv(denied.SelectMany((text, index) => new[] { Row(index * 2, false, "询问"), Row(index * 2 + 1, true, text) })
                .Concat(new[] { Row(40, false, "外部", "", "Other"), Row(41, true, "外部", "", "Other"),
                    Row(42, false, "群聊").Replace("private.text", "group.text"), Row(43, true, "动态").Replace("private.text", "moment.text") }).ToArray());
            Check("T10.filters", !blocked.Examples.Any() && blocked.Issues.Count == 22, "pairs=" + blocked.Examples.Count + " issues=" + blocked.Issues.Count);
            var clean = Csv(Row(0, false, "虚构甲。订单号：QAZ123。地址：合成路9号。"), Row(1, true, "Self。Peer。QAAccount。00000000000。demo@example.invalid"));
            var pair = clean.Examples.Single();
            var samples = new Samples(clean.Examples, Rules());
            Check("T10.mask", pair.Before.Contains("QAZ123") && pair.Input == "〈匿名〉。〈订单〉。〈地点〉。" &&
                samples.Items.Single().Reply == "〈匿名〉。〈匿名〉。〈匿名〉。〈联系方式〉。〈联系方式〉", "beforeLocal=true inputLength=" + pair.Input.Length + " replyLength=" + pair.Reply.Length);
            pair.Reply = "电话 00000000000";
            Check("T10.edit", Blocked(() => new Samples(clean.Examples, Rules()), "请修订"), "review rechecked");
            var grouped = Csv(Row(0, false, "请确认"), Row(1, true, PhoneReply));
            bool kept = grouped.Examples.Any() && new Samples(grouped.Examples, Rules()).Items.Any(item => item.Reply.Contains(PhoneReply));
            Check("T10.grouped-phone", !kept, "dottedPhoneIntact=" + kept);
            var wire = new Transport();
            using (var api = wire.Client())
            {
                var batch = Batch(500, includePhone: true);
                var flow = Open("mask");
                flow.Accept(batch, "synthetic-csv", batch.Card());
                flow.Submit(api, true, 10, 30);
                int matches = wire.Files.SelectMany(file => file).Count(row => row.messages[1].role == "assistant"
                    && row.messages[1].content.Contains(PhoneReply));
                Check("T10.phone-payload", wire.Files.Count == 2 && matches == 0, "mockFiles=" + wire.Files.Count + " intactAssistantRows=" + matches);
            }
        }

        const string PhoneReply = "联系电话：000.0000.0000";
        static string Question(int index) { return "询问" + (char)(0x5500 + index) + "项目"; }
        static string Answer(int index) { return "好的" + (char)(0x6100 + index) + "安排"; }

        static Samples Batch(int count, bool contacts = false, bool includePhone = false)
        {
            var rules = Rules();
            if (contacts) rules.Only = null;
            var source = new StringBuilder(ImportRules.Columns).AppendLine();
            for (int index = 0; index < count; index++)
            {
                string peer = contacts ? "Alias" + (index % 10) : "Peer";
                int start = contacts ? index * 60 : (index / 2) * 60 + (index % 2) * 2;
                source.AppendLine(Row(start, false, Question(index), "", peer));
                source.AppendLine(Row(start + 1, true, includePhone && index == 10 ? PhoneReply : Answer(index), "", peer));
            }
            var report = HistoryImport.Preview(new StringReader(source.ToString()), false, rules);
            return new Samples(report.Examples, rules);
        }

        static void SplitCases()
        {
            var duplicate = Csv(Row(0, false, "安排测试吗"), Row(1, true, "可以"), Row(60, false, "安排测试吗"), Row(61, true, "可以"),
                Row(120, false, "安排测试吗？呀"), Row(121, true, "可以！"), Row(180, false, "已排除"), Row(181, true, "无需"));
            duplicate.Examples.Last().Exclude = true;
            var dedup = new Samples(duplicate.Examples, Rules());
            Check("T10.duplicates", dedup.Removed.Count == 2 && dedup.Items.Single().Origin == "2,3", "removed=" + dedup.Removed.Count);
            foreach (bool contacts in new[] { false, true })
            {
                var rows = Batch(20, contacts).Items;
                Check(contacts ? "T10.contact" : "T10.segment", rows.Count == 20 && Enumerable.Range(0, 20).All(index =>
                    rows.Count(item => item.Input == Question(index) && item.Reply == Answer(index)
                        && item.Set == ExpectedSet(contacts ? index % 10 : index / 2)) == 1),
                    "split=" + String.Join("/", rows.GroupBy(item => item.Set).Select(group => group.Count())));
            }
            Check("T10.discard-core", Open("preview").State.Version == null && !Directory.Exists(Path.Combine(root, "preview")), "no approval; no journal; UI not invoked");
            var approved = Batch(20);
            var card = approved.Card() + "仅合成演练。";
            Open("preview").Accept(approved, "synthetic", card);
            var state = Open("preview").State;
            Check("T10.card", state.Card == card && card.Contains(Answer(0)) && !card.Contains(Answer(19)) && state.Stage == "本地批准，未上传"
                && state.Model == null && state.TaskId == null && state.Training == null, "edited=true localOnly=" + (state.Training == null));
        }

        static string ExpectedSet(int group) { return group < 8 ? "训练" : group == 8 ? "验证" : "留出"; }
    }
}
