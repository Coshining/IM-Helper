using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IMHelper.Learning
{
    internal static class Privacy
    {
        static readonly string[] CalendarFormats = { "yyyy-MM-dd", "yyyy'/'MM'/'dd", "yyyy.MM.dd" };

        static string MaskContact(Match match)
        {
            DateTime date;
            return DateTime.TryParseExact(match.Value, CalendarFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                ? match.Value : "〈联系方式〉";
        }

        const string Reject = @"支付|转账|私密|病历|诊断|身份证|银行卡|验证码|密码|口令|密钥|收款|红包|性爱|撤回|系统消息|自动回复|机器人|草稿|AI生成|作为AI|\[(图片|语音|视频|文件|动画表情)\]|https?://|(?:secret|token|password|bearer|api[_-]?key|sk-|AKIA|BEGIN PRIVATE)|[a-z0-9_\-]{24,}|\d{15,}";

        internal static string Clean(string text, IEnumerable<string> names = null)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 1600) return null;
            text = text.Trim();
            if (Regex.IsMatch(Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"[\s\p{Cf}]+", ""), Reject, RegexOptions.IgnoreCase)) return null;
            text = Regex.Replace(text, @"(?:订单号?|单号|快递号|运单号)[:：\s]*[\w-]+", "〈订单〉");
            text = Regex.Replace(text, @"[\w.+-]+@[\w.-]+|[+＋(（]?\d(?:[\s\p{Cf}\p{Pd}\u2212.．。·•()（）/／]*\d){6,}|(?:微信号|wxid)[:：_\s]*[\w-]+", MaskContact);
            text = Regex.Replace(text, @"(?:地址|住址|寄到|住在|[\u4e00-\u9fa5]{2,}(?:路|街|巷|小区)\d)[^,。;\n]*", "〈地点〉");
            text = Regex.Replace(text, @"(?:姓名|收件人|联系人|我叫)[:：\s]*[\p{L}·]{2,}|[\u4e00-\u9fa5]{1,3}(?:先生|女士|经理|老师)", "〈称呼〉");
            if (names != null) foreach (string name in names.Where(item => !String.IsNullOrWhiteSpace(item)).OrderByDescending(item => item.Length))
                text = text.Replace(name, "〈匿名〉");
            return text;
        }

        internal static string Hash(string value)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        internal static bool Reviewed(string value)
        {
            return value != null && Clean(value) == value;
        }
    }

    internal sealed class Example
    {
        public string Source { get; set; }
        public string Before { get; set; }
        public string Input { get; set; }
        public string Reply { get; set; }
        public bool Exclude { get; set; }
        internal string Contact;
        internal int Segment;
        internal long Time;
    }

    public sealed class Sample
    {
        public string Input { get; set; }
        public string Reply { get; set; }
        public string Set { get; set; }
        public string Origin { get; set; }
    }

    internal sealed class Samples
    {
        internal readonly List<Sample> Items = new List<Sample>();
        internal readonly string Account;
        internal readonly string[] Contacts;
        internal readonly List<string> Removed = new List<string>();
        internal const string Train = "训练", Validation = "验证", Hold = "留出";

        internal Samples(IEnumerable<Example> review, ImportRules rules)
        {
            var rows = new List<Example>();
            var unique = new Similarity();
            foreach (var item in review.Where(item => !item.Exclude).OrderBy(item => item.Time))
            {
                var names = rules.Names.Concat(new[] { rules.Account, rules.Self, item.Contact });
                if (item.Input == null || item.Reply == null || Privacy.Clean(item.Input, names) != item.Input || Privacy.Clean(item.Reply, names) != item.Reply)
                    throw new InvalidOperationException("请修订或排除第 " + item.Source + " 行，仍含标识或敏感内容。");
                if (unique.Add(item.Input, item.Reply)) rows.Add(item);
                else Removed.Add(item.Source + "：重复或近似样本");
            }
            if (rows.Count == 0) throw new InvalidOperationException("没有可用样本。");
            Account = rules.Account;
            Contacts = rows.Select(item => item.Contact).Distinct().ToArray();
            bool separate = Contacts.Length > 1;
            var groups = rows.GroupBy(item => separate ? item.Contact : item.Segment.ToString()).ToList();
            if (separate) groups = groups.OrderByDescending(group => group.Count()).ToList();
            int first = Math.Max(1, (int)Math.Round(rows.Count * 0.8));
            int second = (int)Math.Round(rows.Count * 0.9);
            int position = 0;
            foreach (var group in groups)
            {
                int remaining = groups.Count - position++;
                string set = Items.Count == 0 || (Items.Count < first && remaining > 2) ? Train :
                    remaining > 1 && (Items.Count < second || !Items.Any(item => item.Set == Validation)) ? Validation : Hold;
                foreach (var item in group) Items.Add(new Sample { Input = item.Input, Reply = item.Reply, Set = set, Origin = item.Source });
            }
        }

        internal string Card()
        {
            var replies = Items.Where(item => item.Set == Train).Select(item => item.Reply).ToArray();
            Func<string, string> frequency = pattern => String.Join("、", replies.SelectMany(text => Regex.Matches(text, pattern).Cast<Match>())
                .GroupBy(match => match.Value).OrderByDescending(group => group.Count()).Take(3).Select(group => group.Key).DefaultIfEmpty("未见"));
            return String.Format("每条约 {0:0} 字；称呼：{1}；语气：{2}；标点：{3}；表情：{4}。\r\n禁用表达：保证、绝对、代为承诺。\r\n仅模仿语气，不引用事实。示例：{5}",
                replies.Average(text => text.Length), frequency("^(您好|你好|您|你|亲|大家|〈称呼〉)"), frequency("谢谢|好的|嗯+|哈哈+|哦|啦|呀|好哒|呢|吧"),
                frequency(@"[,。!?:;~…]"), frequency(@"[\uD800-\uDBFF][\uDC00-\uDFFF]|\[[^\]]{1,4}\]"), String.Join(" / ", replies.Where(text => text.Length < 60).Take(2)));
        }
    }

    internal sealed class Similarity
    {
        readonly HashSet<string> inputs = new HashSet<string>();
        readonly Dictionary<string, List<int>> index = new Dictionary<string, List<int>>();
        readonly List<int> sizes = new List<int>();

        internal bool Add(string input, string reply)
        {
            string key = Normal(input);
            if (!inputs.Add(key)) return false;
            string text = key + "/" + Normal(reply);
            var grams = new HashSet<string>(Enumerable.Range(0, text.Length-1).Select(pos => text.Substring(pos, 2)));
            var common = new Dictionary<int, int>();
            foreach (string gram in grams)
            {
                List<int> matches;
                if (!index.TryGetValue(gram, out matches)) continue;
                foreach (int id in matches)
                {
                    int hits;
                    common.TryGetValue(id, out hits);
                    common[id] = ++hits;
                    if (hits * 10 >= 4 * (sizes[id] + grams.Count)) return false;
                }
            }
            foreach (string gram in grams)
            {
                if (!index.ContainsKey(gram)) index.Add(gram, new List<int>());
                index[gram].Add(sizes.Count);
            }
            sizes.Add(grams.Count);
            return true;
        }

        static string Normal(string value)
        {
            return Regex.Replace(Regex.Replace(value.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[\s\p{P}\p{Cf}]", ""), @"\d+", "#").TrimEnd('呀','啊','哦','呢','啦');
        }
    }
}
