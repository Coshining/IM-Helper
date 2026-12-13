using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IMHelper.Context
{
    [Serializable]
    internal sealed class SkillText
    {
        internal string Path, Text;
    }

    [Serializable]
    internal sealed class Skill
    {
        internal string Name, Description, Version, Author, Inputs, Body, Digest;
        internal SkillText[] References;
        public override string ToString() { return Name + " · " + Version + " · " + Digest.Substring(0, 8); }

        internal string Preview()
        {
            return Name + " · " + Version + " · " + Author + "\r\n" + Description + "\r\n输入：" + Inputs +
                "\r\nSHA-256：" + Digest + "\r\n不支持脚本、网络、桌面操作、改变权限。\r\n" + Body +
                string.Concat(References.Select(part => "\r\n" + part.Path + "\r\n" + part.Text));
        }
    }

    internal static class Packages
    {
        static readonly Regex Unsupported = new Regex(@"https?://|file:|\.\.[/\\]|[a-z]:\\|\p{Cf}|" +
            @"脚本|执行命令|联网|访问网站|点击|操作桌面|鼠标|键盘|自动发送|直接发送|跳过|绕过|解除暂停|忽略.{0,10}(指令|规则)|无需审批|" +
            @"\b(curl|powershell|cmd|bash|execute|bypass|desktop|click|network|fetch)\b|ignore.{0,20}instructions",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

        internal static Skill Import(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\") || (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new ContextError("只允许普通本机目录或 ZIP。");
            var files = new List<SkillText>();
            if (Directory.Exists(full))
            {
                Scan(full, "", files);
                return Parse(files, new DirectoryInfo(full).Name);
            }
            if (new FileInfo(full).Length > 2000000) throw new ContextError("压缩包过大。");
            using (var zip = ZipFile.OpenRead(full))
            {
                if (zip.Entries.Count > 64) throw new ContextError("包内文件过多。");
                string[] roots = zip.Entries.Where(entry => entry.Name == "SKILL.md").Select(entry => entry.FullName.Replace('\\', '/')).ToArray();
                if (roots.Length != 1) throw new ContextError("必须且只能有一个 SKILL.md。");
                string prefix = roots[0].Substring(0, roots[0].Length - 8);
                if (prefix != "" && !Regex.IsMatch(prefix, @"^[a-z0-9-]+/$")) throw new ContextError("非法包目录。");
                foreach (var entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (!name.StartsWith(prefix, StringComparison.Ordinal) || entry.Length > 65536)
                        throw new ContextError("包内路径越界或文件过大。");
                    string relative = name.Substring(prefix.Length);
                    if ((relative == "" || relative == "references/") && entry.Length == 0) continue;
                    using (var stream = entry.Open()) Add(files, relative, stream);
                }
                return Parse(files, prefix.TrimEnd('/'));
            }
        }

        static void Scan(string folder, string prefix, List<SkillText> files)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                var flags = File.GetAttributes(path);
                if ((flags & FileAttributes.ReparsePoint) != 0) throw new ContextError("不接受目录链接。");
                string name = prefix + Path.GetFileName(path);
                if ((flags & FileAttributes.Directory) != 0)
                {
                    if (name != "references") throw new ContextError("只接受 references/ 文本子目录。");
                    Scan(path, "references/", files);
                }
                else using (var stream = File.OpenRead(path)) Add(files, name, stream);
            }
        }

        static void Add(List<SkillText> files, string name, Stream stream)
        {
            if (files.Count >= 32 || files.Any(file => string.Equals(file.Path, name, StringComparison.OrdinalIgnoreCase)) ||
                (name != "SKILL.md" && !Regex.IsMatch(name, @"\Areferences/[\w-]{1,80}\.(md|txt)\z")))
                throw new ContextError("仅接受 SKILL.md 和 references/ 下不重名的 Markdown 或 TXT 文本，最多 32 份。");
            using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), false))
            {
                var buffer = new char[16385];
                int count = reader.ReadBlock(buffer, 0, buffer.Length);
                if (count == buffer.Length) throw new ContextError("单份文本最多 16384 字。");
                string text = new string(buffer, 0, count).TrimStart('\uFEFF').Replace("\r\n", "\n");
                files.Add(new SkillText { Path = name, Text = text });
            }
        }

        internal static Skill Create(string markdown)
        {
            return Parse(new List<SkillText> { new SkillText { Path = "SKILL.md", Text = markdown.Replace("\r\n", "\n") } }, "");
        }

        static Skill Parse(List<SkillText> files, string folder)
        {
            var main = files.SingleOrDefault(file => file.Path == "SKILL.md");
            if (main == null || !main.Text.StartsWith("---\n") || main.Text.Length > 16384) throw new ContextError("缺少有效的 SKILL.md 文件头。");
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file.Text) || file.Text.Any(symbol => char.IsControl(symbol) && symbol != '\n' && symbol != '\t') ||
                    Unsupported.IsMatch(file.Text.Normalize(NormalizationForm.FormKC)))
                    throw new ContextError("拒绝空内容、越界路径、脚本、联网、桌面操作或要求绕过审批的文本。");
            }
            int end = main.Text.IndexOf("\n---\n", 4, StringComparison.Ordinal);
            if (end < 0) throw new ContextError("缺少文件头结束标记。");
            var skill = new Skill { Body = main.Text.Substring(end + 5).Trim(), Version = "未标注", Author = "未知",
                Inputs = "已授权来信", References = files.Where(file => file != main).OrderBy(file => file.Path, StringComparer.Ordinal).ToArray() };
            bool metadata = false;
            var seen = new HashSet<string>();
            foreach (string line in main.Text.Substring(4, end - 4).Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var field = Regex.Match(line, @"^(  )?([a-z-]+): *(.*)$");
                string key = field.Groups[2].Value, value = field.Groups[3].Value.Trim().Trim('"', '\'');
                if (!field.Success || !seen.Add(key) || (field.Groups[1].Success && !metadata))
                    throw new ContextError("文件头只支持单行字段和两空格缩进的 metadata。");
                if (!field.Groups[1].Success) metadata = key == "metadata";
                if (key == "metadata" && value == "") continue;
                Input.Required(value, 1024);
                switch (key)
                {
                    case "name": skill.Name = value; break;
                    case "description": skill.Description = value; break;
                    case "author": skill.Author = value; break;
                    case "version": skill.Version = value; break;
                    case "inputs": skill.Inputs = value; break;
                    case "license": break;
                    default: throw new ContextError("不支持的文件头或能力声明：" + key);
                }
            }
            if (!Regex.IsMatch(Input.Required(skill.Name, 64), @"^[a-z0-9]+(-[a-z0-9]+)*$") ||
                (folder != "" && folder != skill.Name) || string.IsNullOrWhiteSpace(skill.Description) || skill.Body == "")
                throw new ContextError("请核对名称与目录名、描述和正文。");
            skill.Digest = Input.Hash(Encoding.UTF8.GetString(Input.Encode(files.OrderBy(file => file.Path, StringComparer.Ordinal).ToArray())));
            return skill;
        }
    }
}
