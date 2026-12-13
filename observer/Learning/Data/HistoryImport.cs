using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.Serialization.Json;
using System.Xml;
using System.Xml.Linq;

namespace IMHelper.Learning
{
    internal sealed class ImportRules
    {
        internal const string Columns = "contact,speaker,mine,time,type,text,id";
        internal string Account { get; set; }
        internal string Self { get; set; }
        internal string Only { get; set; }
        internal string Mapping = Columns;
        internal string[] Excluded = new string[0], Names = new string[0];
        internal DateTimeOffset Start = DateTimeOffset.MinValue, End = DateTimeOffset.MaxValue;

        internal static DateTimeOffset Time(string text)
        {
            DateTimeOffset time;
            if (!Regex.IsMatch(text, @"(?:Z|[+-]\d\d:\d\d)$") || !DateTimeOffset.TryParseExact(text,
                new[] { "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK" }, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out time)) throw new FormatException("时间须含时区");
            return time;
        }
    }

    internal sealed class HistoryRow
    {
        internal int Line, Part;
        internal DateTimeOffset Time;
        internal string Contact, Text, Raw, Reason, Id;
        internal bool Mine;
    }

    internal sealed class HistoryImport
    {
        internal readonly List<string> First = new List<string>(), Issues = new List<string>();
        internal readonly List<Example> Examples = new List<Example>();
        internal int Count;

        internal static HistoryImport Preview(TextReader file, bool json, ImportRules rules)
        {
            if (String.IsNullOrWhiteSpace(rules.Account) || String.IsNullOrWhiteSpace(rules.Self) || rules.Start > rules.End)
                throw new InvalidOperationException("请核实账号、本人标识及时间范围。");
            string[] names = rules.Mapping.Split(',').Select(value => value.Trim()).ToArray();
            if (names.Length < 6 || names.Length > 7 || names.Distinct().Count() != names.Length || names.Any(String.IsNullOrEmpty))
                throw new InvalidOperationException("字段映射需要六个不同字段，末尾可加消息 ID。");
            var report = new HistoryImport();
            string[] header = json ? null : Csv(file.ReadLine() ?? "");
            if (!json && (header.Distinct().Count() != header.Length || names.Take(6).Except(header).Any()))
                throw new InvalidOperationException("CSV 表头与映射不符或重复。");
            var rows = new List<HistoryRow>();
            string raw;
            int barrier = 0;
            while ((raw = file.ReadLine()) != null)
            {
                int line = ++report.Count + (json ? 0 : 1);
                if (report.Count > 20000) throw new InvalidOperationException("每批最多 2 万行，请分批审核。");
                try
                {
                    var fields = json ? Json(raw, names) : Map(Csv(raw), header, names);
                    var row = Parse(fields, rules, line);
                    if (report.Count <= 20) report.First.Add(line + " " + row.Contact + " " + fields[1] + " " + fields[3] + " " + row.Raw + " → " + (row.Reason ?? row.Text));
                    if (row.Reason != null) report.Issues.Add(line + "：" + row.Reason);
                    row.Part = barrier;
                    rows.Add(row);
                }
                catch (Exception error)
                {
                    if (!(error is FormatException || error is XmlException || error is ArgumentException)) throw;
                    barrier++;
                    string issue = line + "：格式错误、缺字段或时间无时区";
                    report.Issues.Add(issue);
                    if (report.Count <= 20) report.First.Add(issue);
                }
            }
            foreach (var chat in rows.GroupBy(row => new { row.Contact, row.Part })) report.Pair(chat);
            return report;
        }

        static HistoryRow Parse(string[] fields, ImportRules rules, int line)
        {
            if (fields.Take(6).Any(String.IsNullOrWhiteSpace)) throw new FormatException();
            var row = new HistoryRow { Contact = fields[0], Time = ImportRules.Time(fields[3]), Line = line,
                Raw = fields[5], Id = fields.ElementAtOrDefault(6), Mine = fields[1] == rules.Self };
            if (fields[4] != "private.text" || row.Contact == rules.Self || Regex.IsMatch(row.Contact,"@chatroom|群聊|朋友圈|敏感"))
                row.Reason = "非普通私聊真人文本";
            else if ((row.Mine ? "true" : "false") != fields[2].ToLowerInvariant() || (!row.Mine && fields[1] != row.Contact))
                row.Reason = "身份或方向冲突";
            else if ((!String.IsNullOrEmpty(rules.Only) && row.Contact != rules.Only) || rules.Excluded.Contains(row.Contact)
                || row.Time < rules.Start || row.Time > rules.End) row.Reason = "不在范围";
            else
            {
                row.Text = Privacy.Clean(row.Raw, rules.Names.Concat(new[] { rules.Self, row.Contact, rules.Account }));
                if (row.Text == null) row.Reason = "敏感、超长、占位、机器人或草稿";
            }
            return row;
        }

        void Pair(IEnumerable<HistoryRow> chat)
        {
            var seen = new HashSet<string>();
            var input = new List<HistoryRow>();
            var target = new List<HistoryRow>();
            DateTimeOffset last = DateTimeOffset.MinValue;
            int segment = 0;
            Action flush = () => {
                if (target.Count > 0 && input.Count > 0)
                {
                    var pair = new Example { Contact = input[0].Contact, Segment = segment, Time = input[0].Time.UtcTicks,
                        Source = String.Join(",", input.Concat(target).Select(row => row.Line)),
                        Before = String.Join(" / ", input.Select(row => row.Raw)) + " → " + String.Join(" / ", target.Select(row => row.Raw)),
                        Input = String.Join("\n", input.Select(row => row.Text)), Reply = String.Join("\n", target.Select(row => row.Text)) };
                    if (Privacy.Clean(pair.Input) != null && Privacy.Clean(pair.Reply) != null) Examples.Add(pair);
                    else Issues.Add(pair.Source + "：合并后敏感或超长");
                }
                else foreach (var item in input.Concat(target)) Issues.Add(item.Line + "：无配对");
                input.Clear(); target.Clear();
            };
            foreach (var row in chat.OrderBy(item => item.Time).ThenBy(item => item.Line))
            {
                if (row.Reason != null) { flush(); segment = 0; continue; }
                if (!seen.Add(String.IsNullOrEmpty(row.Id) ? "t:" + row.Time.UtcTicks + row.Mine + row.Raw : "i:" + row.Id))
                { Issues.Add(row.Line + "：重复消息"); continue; }
                if (segment == 0 || (row.Time - last).TotalMinutes > 30) { flush(); segment = row.Line; }
                else if (!row.Mine && target.Count > 0) flush();
                (row.Mine ? target : input).Add(row);
                last = row.Time;
            }
            flush();
        }

        static string[] Json(string line, string[] names)
        {
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(line), new XmlDictionaryReaderQuotas()))
            {
                var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
                if ((string)root.Attribute("type") != "object") throw new FormatException();
                var nodes = root.Elements().ToArray();
                if (nodes.Any(node => node.HasElements || (string)node.Attribute("type") == "null")) throw new FormatException();
                return Map(nodes.Select(node => node.Value).ToArray(), nodes.Select(node => (string)node.Attribute("item") ?? node.Name.LocalName).ToArray(), names);
            }
        }

        static string[] Map(string[] fields, string[] header, string[] names)
        {
            if (fields.Length != header.Length || header.Distinct().Count() != header.Length) throw new FormatException();
            return names.Select(name => fields.ElementAtOrDefault(Array.IndexOf(header, name)) ?? "").ToArray();
        }

        static string[] Csv(string line)
        {
            var result = new List<string>();
            var value = new StringBuilder();
            bool quoted = false, closed = false;
            for (int pos = 0; pos < line.Length; pos++)
            {
                char current = line[pos];
                if (quoted && current == '"' && pos + 1 < line.Length && line[pos+1] == '"') { value.Append(current); pos++; }
                else if (quoted && current == '"') { quoted = false; closed = true; }
                else if (!quoted && current == ',') { result.Add(value.ToString()); value.Clear(); closed = false; }
                else if (closed) throw new FormatException();
                else if (current == '"' && value.Length == 0) quoted = true;
                else if (current == '"') throw new FormatException();
                else value.Append(current);
            }
            if (quoted) throw new FormatException();
            result.Add(value.ToString());
            return result.ToArray();
        }
    }
}
