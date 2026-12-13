using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Runtime.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace IMHelper.Context
{
    [Serializable]
    internal sealed class Passage
    {
        internal string Location, Text, Index;
        [OptionalField] internal string Question;
        [OptionalField] internal string Answer;
    }

    internal static class Documents
    {
        internal static Passage[] Import(string path)
        {
            var file = new FileInfo(path);
            if (file.FullName.StartsWith(@"\\") || file.Length > 16 * 1024 * 1024 ||
                (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new ContextError("仅支持本机不超过 16 MB 的普通文件。");
            switch (file.Extension.ToLowerInvariant())
            {
                case ".txt": case ".md": return Split(File.ReadAllText(path, new UTF8Encoding(false, true)));
                case ".docx": return Split(Word(path));
                case ".pdf": return Split(Pdf.Read(file.FullName));
                default: throw new ContextError("请选择 TXT、Markdown、DOCX 或带文本层的 PDF。");
            }
        }

        static string Word(string path)
        {
            using (var zip = ZipFile.OpenRead(path))
            {
                var part = zip.GetEntry("word/document.xml");
                if (part == null || part.Length > 8000000) throw new ContextError("DOCX 正文缺失或过大。");
                using (var stream = part.Open())
                using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8000000 }))
                {
                    XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                    return string.Join("\n", XDocument.Load(reader).Descendants(word + "p").Select(paragraph =>
                        string.Concat(paragraph.Descendants(word + "t").Select(node => node.Value))));
                }
            }
        }

        internal static Passage[] Answer(string question, string answer)
        {
            var parts = Split("问：" + Input.Required(question, 128) + " 答：" + Input.Required(answer, 340));
            parts[0].Question = question;
            parts[0].Answer = answer;
            return parts;
        }

        internal static string Normalize(string text)
        {
            return new string(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        }

        internal static Passage[] Split(string text)
        {
            if (text.Length > 500000 || text.Contains('\0')) throw new ContextError("正文过大或不是文本。");
            var result = new List<Passage>();
            string section = "正文";
            int line = 0;
            using (var reader = new StringReader(text))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    line++;
                    if (raw.StartsWith("#") && raw.Length <= 100) { section = raw; continue; }
                    for (int start = 0; start < raw.Length; )
                    {
                        int end = Math.Min(start + 500, raw.Length);
                        if (char.IsHighSurrogate(raw[end - 1])) end--;
                        if (end == start) throw new ContextError("文本编码不完整。");
                        string quote = raw.Substring(start, end - start).Trim();
                        if (Normalize(quote).Length > 0)
                            result.Add(new Passage { Location = section + " · 第" + line + "段/" + (start + 1),
                                Text = quote, Index = Normalize(section + " " + quote) });
                        start = end;
                        if (result.Count > 5000) throw new ContextError("单份资料最多 5000 个片段。");
                    }
                }
            }
            if (result.Count == 0) throw new ContextError("未提取到正文，请检查扫描件或文本层。");
            return result.ToArray();
        }
    }
}
