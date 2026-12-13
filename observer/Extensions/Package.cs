using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class Settings
    {
        private readonly Dictionary<string, string> values = new Dictionary<string, string>();
        internal Settings(string text)
        {
            foreach (string line in text.Split('\n'))
            {
                if (String.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#")) continue;
                var match = Regex.Match(line, "^ *([a-z_][a-z_0-9]*) *= *\"([^\"\\\\\\p{C}]{1,160})\" *$");
                string field = match.Groups[1].Value;
                if (!match.Success || values.ContainsKey(field)) throw new InvalidDataException("toml.field");
                values.Add(field, match.Groups[2].Value);
            }
        }

        internal string Read(string field, string pattern = "[A-Za-z0-9_.-]+")
        {
            string value;
            if (!values.TryGetValue(field, out value) || !Regex.IsMatch(value, "^" + pattern + "$"))
                throw new InvalidDataException("toml." + field);
            values.Remove(field);
            return value;
        }

        internal Version VersionOf(string field)
        {
            Version version;
            if (!Version.TryParse(Read(field), out version)) throw new InvalidDataException("toml." + field);
            return version;
        }

        internal string[] Set(string field, params string[] allowed)
        {
            var items = Read(field, "[a-z.,]+").Split(',');
            if (items.Except(allowed).Any() || items.Distinct().Count() != items.Length)
                throw new InvalidDataException("toml." + field);
            return items;
        }

        internal void Finish() { if (values.Count != 0) throw new InvalidDataException("toml.extra"); }
    }

    internal sealed class Package
    {
        internal readonly string Folder, Id, Target, Entry, Digest, Compatibility, Layout;
        internal readonly Version Version, Lowest, Highest;
        internal readonly string[] Capabilities, Permissions;
        internal readonly Selectors Rules;
        internal bool IsProgram { get { return Rules == null; } }
        internal string Executable { get { return Path.Combine(Folder, Entry); } }
        internal const string Manifest = "manifest.toml";

        internal static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private string Text(string name)
        {
            var path = Path.Combine(Folder, name);
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 65536 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("package." + name);
            var text = Codec.Utf8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            if (String.IsNullOrWhiteSpace(text) || text.Contains('\0')) throw new InvalidDataException("package." + name);
            return text;
        }

        internal Package(string folder, bool seal = false)
        {
            Folder = Path.GetFullPath(folder);
            if (new Uri(Folder).IsUnc || (File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("package.folder");
            string raw = Text(Manifest);
            var config = new Settings(raw);
            Id = config.Read("id", "[a-z][a-z0-9.-]{2,62}");
            Version = config.VersionOf("version");
            config.Read("protocol", "1");
            if (config.VersionOf("host_min") > new Version(1, 0, 0, 0)) throw new InvalidDataException("toml.host_min");
            Target = config.Read("target", "[a-zA-Z0-9_-][a-zA-Z0-9_. -]*");
            Lowest = config.VersionOf("target_min");
            Highest = config.VersionOf("target_max");
            if (Highest < Lowest) throw new InvalidDataException("toml.target_max");
            Entry = config.Read("entry", "(rules\\.toml|[A-Za-z][A-Za-z0-9_-]*\\.exe)");
            Capabilities = config.Set("capabilities", "observe", "attest", "inbox.scan", "inbox.open", "history", "send", "feed");
            Permissions = config.Set("permissions", "read", "open", "write", "network", "capture");
            if (!Capabilities.Contains("observe") || !Permissions.Contains("read") ||
                (Capabilities.Contains("send") && !Permissions.Contains("write")) ||
                (Capabilities.Contains("inbox.open") && !Permissions.Contains("open")))
                throw new InvalidDataException("toml.permissions");
            string claimed = config.Read("sha256", "[a-f0-9]{64}");
            config.Finish();
            var allowed = new[] { Manifest, Entry, "samples.toml", "compatibility.txt" };
            var entries = Directory.GetFileSystemEntries(Folder);
            if (entries.Length != 4 || entries.Select(Path.GetFileName).Except(allowed).Any() ||
                entries.Any(path => (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0))
                throw new InvalidDataException("package.files");
            var samples = Text("samples.toml");
            var fixture = new Settings(samples);
            Layout = fixture.Read("layout", "[AB]");
            fixture.Finish();
            Compatibility = Text("compatibility.txt");
            byte[] content;
            if (Entry == "rules.toml")
            {
                if (Capabilities.Length != 1 || Permissions.Length != 1) throw new InvalidDataException("rules.permissions");
                var rules = Text(Entry);
                Rules = new Selectors(new Settings(rules));
                content = Codec.Utf8.GetBytes(rules);
            }
            else
            {
                if (new FileInfo(Executable).Length > 33554432) throw new InvalidDataException("package.entry");
                content = File.ReadAllBytes(Executable);
            }
            var blank = Regex.Replace(raw, "(?m)^( *sha256 *= *\")[a-f0-9]{64}", "${1}");
            Digest = Hash(Codec.Utf8.GetBytes(blank + "\0" + samples + "\0" + Compatibility + "\0" + Hash(content)));
            if (seal) File.WriteAllText(Path.Combine(Folder, Manifest),
                Regex.Replace(raw, "(?m)^( *sha256 *= *\")[a-f0-9]{64}", "${1}" + Digest), Codec.Utf8);
            else if (claimed != Digest) throw new InvalidDataException("toml.sha256");
        }

        internal string[] Grant(string acceptedDigest, string[] approved, string[] detected, string[] policy)
        {
            if (Digest != acceptedDigest || Permissions.Except(approved).Any()) throw new InvalidDataException("approval.digest");
            return Capabilities.Intersect(detected).Intersect(policy).ToArray();
        }
    }
}
