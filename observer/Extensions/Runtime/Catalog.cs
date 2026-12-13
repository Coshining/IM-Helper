using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class Catalog
    {
        private readonly string file;
        private readonly List<string[]> entries = new List<string[]>();
        internal string[] Ids { get { return entries.Select(entry => entry[0]).Distinct().ToArray(); } }

        internal static Catalog ForAccount(string account)
        {
            return new Catalog(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "IM-Helper", "Plugins"), account);
        }

        internal Catalog(string directory, string account)
        {
            file = Path.Combine(directory, Package.Hash(Codec.Utf8.GetBytes(account)) + ".dat");
            if (!File.Exists(file)) return;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            foreach (var line in Codec.Utf8.GetString(bytes).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('\t');
                if (parts.Length != 3) throw new InvalidDataException("catalog.record");
                entries.Add(parts);
            }
        }

        private void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var bytes = Codec.Utf8.GetBytes(String.Join("\n", entries.Select(fields => String.Join("\t", fields))));
            var temp = file + ".tmp";
            File.WriteAllBytes(temp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
        }

        internal void Install(Package item)
        {
            if (item.Folder.IndexOfAny(new[] { '\n', '\r', '\t' }) >= 0) throw new InvalidDataException("catalog.path");
            entries.RemoveAll(fields => fields[0] == item.Id && fields[1] == item.Digest);
            entries.Insert(0, new[] { item.Id, item.Digest, item.Folder });
            Save();
        }

        internal Package Load(string id, bool previous)
        {
            var fields = entries.Where(entry => entry[0] == id).Skip(previous ? 1 : 0).FirstOrDefault();
            if (fields == null) throw new InvalidDataException("没有可回退的旧版本");
            var package = new Package(fields[2]);
            if (package.Id != fields[0] || package.Digest != fields[1]) throw new InvalidDataException("catalog.digest");
            return package;
        }

        internal void Remove(string id)
        {
            entries.RemoveAll(fields => fields[0] == id);
            Save();
        }
    }
}
