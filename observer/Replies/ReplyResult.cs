using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace IMHelper.Replies
{
    public enum ReplyDecision { Block, Human, Clarify, Review }

    public sealed class ReplyCandidate
    {
        public string Body { get; private set; }
        public string Tone { get; private set; }

        internal ReplyCandidate(string body, string tone) { Body = body; Tone = tone; }
    }

    public sealed class ReplyResult
    {
        public ReplyStatus Status { get; internal set; }
        public ReadOnlyCollection<ReplyCandidate> Candidates { get; internal set; }
        public int RecommendedIndex { get; internal set; }
        public string Judgment { get; internal set; }
        public string Basis { get; internal set; }
        public ReadOnlyCollection<ReplyEvidence> Citations { get; internal set; }
        public string Risk { get; internal set; }
        public ReplyDecision Decision { get; internal set; }
        public string Next { get; internal set; }
        public int InputTokens { get; internal set; }
        public int OutputTokens { get; internal set; }
        public decimal? ChargeYuan { get; internal set; }
        public decimal ReservedYuan { get; internal set; }
        public int HttpStatus { get; internal set; }

        internal ReplyResult(ReplyStatus status)
        {
            Status = status;
            RecommendedIndex = -1;
            Candidates = Array.AsReadOnly(new ReplyCandidate[0]);
            Citations = Array.AsReadOnly(new ReplyEvidence[0]);
        }

        internal ReplyResult Suppress(ReplyStatus status)
        {
            return new ReplyResult(status) {
                InputTokens = InputTokens, OutputTokens = OutputTokens, ChargeYuan = ChargeYuan,
                ReservedYuan = ReservedYuan, HttpStatus = HttpStatus
            };
        }
    }

    public static class DemoReplyService
    {
        public static ReplyResult Sample()
        {
            return new ReplyResult(ReplyStatus.Demo) {
                Candidates = Array.AsReadOnly(new[] {
                    new ReplyCandidate("方便说下对方报价包含哪些服务吗？", "直接"),
                    new ReplyCandidate("要不先一起核对一下规格和服务范围？", "委婉")
                }),
                RecommendedIndex = 0, Judgment = "虚构演示：对方提到其他报价。", Basis = "未提供可比规格。",
                Risk = "涉及议价", Decision = ReplyDecision.Human, Next = "由本人核对报价。"
            };
        }
    }

    internal static class ReplyParser
    {
        internal const int MaxBytes = 65536;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        private static XElement Require(XElement value, string type, int count = -1)
        {
            if (value == null || (string)value.Attribute("type") != type || (count >= 0 && value.Elements().Count() != count))
                throw new InvalidDataException();
            return value;
        }

        private static XElement Read(byte[] bytes)
        {
            if (bytes.Length > MaxBytes) throw new InvalidDataException();
            var quotas = new XmlDictionaryReaderQuotas { MaxDepth = 12, MaxStringContentLength = MaxBytes };
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(bytes, 0, bytes.Length, Utf8, quotas, null))
                return Require(XElement.Load(reader, LoadOptions.PreserveWhitespace), "object");
        }

        private static XElement Field(XElement parent, string name, string type)
        {
            return Require(parent.Elements(name).Single(), type);
        }

        private static int Number(XElement field)
        {
            return int.Parse(Require(field, "number").Value, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        private static string Text(XElement parent, string name, int max = 512)
        {
            string text = Field(parent, name, "string").Value.Trim();
            if (text.Length == 0 || text.Length > max || Redactor.UnsafeOutput(text) ||
                text.Any(symbol => char.IsControl(symbol) && symbol != '\n' && symbol != '\r')) throw new InvalidDataException();
            return text;
        }

        private static ReplyCandidate Candidate(XElement item)
        {
            string body = Text(Require(item, "object", 2), "body", 1000);
            if (Regex.IsMatch(body.Normalize(NormalizationForm.FormKC),
                @"[{}]|```|<[/]?think|\[\d+\]|(?:判断|依据|风险|决策|引用|下一步|分析|候选|decision|risk|basis|analysis)\s*:",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new InvalidDataException();
            return new ReplyCandidate(body, Text(item, "tone", 40));
        }

        private static ReplyDecision Decision(string label)
        {
            switch (label)
            {
                case "block": return ReplyDecision.Block;
                case "human": return ReplyDecision.Human;
                case "clarify": return ReplyDecision.Clarify;
                case "review": return ReplyDecision.Review;
                default: throw new InvalidDataException();
            }
        }

        private static string Comparable(string value)
        {
            return Regex.Replace(value.Normalize(NormalizationForm.FormKC), @"[\s\p{P}\p{Cf}]", "").ToUpperInvariant();
        }

        private static bool RepeatsInternal(string body, string field)
        {
            string note = Comparable(field);
            return body == note || (note.Length >= 3 && body.Contains(note));
        }

        private static bool Conversational(string text)
        {
            if (Regex.IsMatch(text, @"\A(?:你好|您好|嗨|谢谢|感谢|不客气|不用谢|不用客气|别客气|早上好|下午好|晚上好|很高兴能帮到你|" +
                @"很高兴见到你|请问有什么可以帮您|有什么可以帮你|今天过得怎么样|HELLO|HI|THANKS|(?:我|让我)?(?:再|先)?(?:核实|确认|查证)(?:一下)?)[呀啊啦呢]?\z")) return true;
            if (text.Length > 64 || Regex.IsMatch(text, @"[0-9元块折%]|[零一二三四五六七八九十百千万]+(?:点|时|件|个|天|日|月|折|套)|" +
                @"客户|用户|意向|判断|分析|风险|库存不足|有货|缺货|售罄|已确认|保证|承诺|约定")) return false;
            return Regex.IsMatch(text, @"\A(?:请问|请确认|方便说下|方便说一下|能否补充|可以补充|您指的是|你指的是|想问|请补充|您想了解|你想了解|您想|你想|您说的|你说的)" +
                @".{0,36}(?:哪|什么|几|吗|呢|具体情况|详细信息).{0,24}\z");
        }

        private static string Claim(string text)
        {
            return Regex.Replace(text.Normalize(NormalizationForm.FormKC).Trim(), @"[\s。！？!?]+$", "");
        }

        private static bool Supported(string body, ReplyEvidence[] citations)
        {
            string normalized = Claim(body);
            if (normalized.Length == 0) return false;
            foreach (var source in citations)
            {
                string quote = Claim(source.Quote);
                if (normalized == quote) return true;
                var answer = Regex.Match(quote, @"\A问\s*:.+?\s+答\s*:\s*(?<answer>.+)\z", RegexOptions.Singleline);
                if (answer.Success && normalized == Claim(answer.Groups["answer"].Value)) return true;
            }
            return Regex.Split(normalized, @"[，,。；;！？!?\r\n]+", RegexOptions.None)
                .All(sentence => Conversational(Comparable(sentence)));
        }

        private static ReplyResult ParseContent(XElement root, ReplyEvidence[] sources, string key)
        {
            var choice = Field(root, "choices", "array").Elements().Single();
            var message = Field(choice, "message", "object");
            if (Text(choice, "finish_reason") != "stop" || Text(message, "role") != "assistant" ||
                message.Elements("tool_calls").Any(node => (string)node.Attribute("type") != "null")) throw new InvalidDataException();
            var content = Require(Read(Utf8.GetBytes(Field(message, "content", "string").Value)), "object", 8);
            if (content.Value.Contains(key)) throw new InvalidDataException();
            var pair = Require(Field(content, "candidates", "array"), "array", 2).Elements().Select(Candidate).ToArray();
            int index = Number(Field(content, "recommended", "number")) - 1;
            if (index < 0 || index > 1 || string.Equals(pair[0].Body, pair[1].Body, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            var ids = Field(content, "citations", "array").Elements().Select(Number).ToArray();
            if (ids.Distinct().Count() != ids.Length || ids.Any(id => id < 1 || id > sources.Length)) throw new InvalidDataException();
            string judgment = Text(content, "judgment"), risk = Text(content, "risk"), next = Text(content, "next");
            string basis = Text(content, "basis");
            var decision = Decision(Text(content, "decision"));
            var citations = ids.Select(id => sources[id - 1]).ToArray();
            foreach (var candidate in pair)
            {
                string body = Comparable(candidate.Body);
                if (body.Length == 0 || RepeatsInternal(body, judgment) || RepeatsInternal(body, next) ||
                    RepeatsInternal(body, risk) || body == Comparable(basis)) throw new InvalidDataException();
                if (!Supported(candidate.Body, citations)) throw new InvalidDataException();
            }
            return new ReplyResult(ReplyStatus.Success) {
                Candidates = Array.AsReadOnly(pair), RecommendedIndex = index, Judgment = judgment,
                Citations = Array.AsReadOnly(citations), Basis = basis,
                Risk = risk, Decision = decision, Next = next
            };
        }

        internal static ReplyResult Parse(byte[] bytes, ReplyEvidence[] sources, ReplySettings settings, string key)
        {
            var result = new ReplyResult(ReplyStatus.InvalidResponse);
            try
            {
                XElement root = Read(bytes);
                if (root.Elements("usage").Any(node => (string)node.Attribute("type") != "null"))
                {
                    var usage = Field(root, "usage", "object");
                    int input = Number(Field(usage, "prompt_tokens", "number"));
                    int output = Number(Field(usage, "completion_tokens", "number"));
                    if (input == 0 || output == 0) throw new InvalidDataException();
                    result.InputTokens = input;
                    result.OutputTokens = output;
                    result.ChargeYuan = settings.Price(input, output);
                }
                if (root.Element("error") != null) return result;
                var parsed = ParseContent(root, sources, key);
                parsed.ChargeYuan = result.ChargeYuan;
                parsed.InputTokens = result.InputTokens;
                parsed.OutputTokens = result.OutputTokens;
                return parsed;
            }
            catch (Exception) { return result; }
        }
    }
}
