using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace IMHelper.Moments
{
    [Serializable]
    internal sealed class Rules
    {
        internal bool Enabled = false, Both = false, Analyze = false, Daily = false, Idle = false;
        internal bool Notify = false, SilentDaily = true;
        internal int Interval = 15, Cutoff = 1200, From = 480, Until = 1320, Cooldown = 15;
        internal string[] Follow = {}, Words = {}, Exclude = {}, Blocked = {};
        internal string AccountControl = "", AuthorControl = "", StablePrefix = "";

        internal string Reason(string author, string text)
        {
            if (!Enabled || Exclude.Contains(author) || Blocked.Any(text.Contains)) return null;
            bool person = Follow.Contains(author);
            string word = Words.FirstOrDefault(text.Contains);
            if (Both ? !person || word == null : !person && word == null) return null;
            return (person ? "关注的人" : "") + (word == null ? "" : (person ? " · " : "") + "关键词：" + word);
        }
    }

    [Serializable]
    internal sealed partial class Book
    {
        internal int Version = 2;
        [OptionalField] internal string OwnerPlugin, OwnerAccount;
        [OptionalField] internal Guid Revision;

        internal void RecordOwner(string verifiedAccount)
        {
            if (Version != 2 || String.IsNullOrWhiteSpace(verifiedAccount)) return;
            if (OwnerAccount != null && (OwnerPlugin != "weixin" || OwnerAccount != verifiedAccount))
                throw new InvalidDataException();
            OwnerPlugin = "weixin";
            OwnerAccount = verifiedAccount;
        }
        internal Rules Rules = new Rules();
        internal List<Mark> Marks = new List<Mark>();
        internal List<Post> Posts = new List<Post>();
        internal DateTime Complete = default(DateTime), LastTry = default(DateTime);
        internal string Status = "未开启";
        internal string Anchor = "";
    }

    internal sealed class Vault : IDisposable
    {
        readonly string path;
        readonly string account;
        readonly byte[] entropy;
        readonly FileStream owner;
        readonly DataContractSerializer codec = new DataContractSerializer(typeof(Book),
            new DataContractSerializerSettings { MaxItemsInObjectGraph = Int32.MaxValue });

        internal static string Hash(string text)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "");
        }

        internal static string Root()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrWhiteSpace(root)) throw new IOException();
            return Path.Combine(root, "IMHelper", "Moments");
        }

        internal Vault(string root, string account)
        {
            if (String.IsNullOrWhiteSpace(account)) throw new ArgumentException("请选择账号");
            this.account = account;
            Directory.CreateDirectory(root);
            string key = Hash("weixin/moments/" + account);
            path = Path.Combine(root, key + ".bin");
            entropy = Encoding.ASCII.GetBytes(key);
            owner = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        internal Book Read()
        {
            File.Delete(path + ".new");
            return Snapshot() ?? new Book();
        }

        internal Book Snapshot()
        {
            if (File.Exists(path + ".new")) throw new InvalidDataException();
            byte[] encrypted;
            try { encrypted = File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
            byte[] bytes = ProtectedData.Unprotect(encrypted, entropy, DataProtectionScope.CurrentUser);
            try
            {
                using (var input = XmlDictionaryReader.CreateBinaryReader(bytes, XmlDictionaryReaderQuotas.Max))
                {
                    Book data = (Book)codec.ReadObject(input);
                    if (data.Version != 1 && data.Version != 2) throw new InvalidDataException();
                    if (data.OwnerAccount != null && (data.OwnerAccount != account || data.OwnerPlugin != "weixin"))
                        throw new InvalidDataException();
                    return data;
                }
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        internal void Write(Book data)
        {
            if (!data.Rules.Enabled) { File.Delete(path); return; }
            if (data.OwnerAccount != null && (data.OwnerAccount != account || data.OwnerPlugin != "weixin"))
                throw new InvalidDataException();
            data.Revision = Guid.NewGuid();
            byte[] encrypted;
            using (var buffer = new MemoryStream())
            {
                using (var writer = XmlDictionaryWriter.CreateBinaryWriter(buffer, null, null, false))
                    codec.WriteObject(writer, data);
                byte[] bytes = buffer.ToArray();
                try { encrypted = ProtectedData.Protect(bytes, entropy, DataProtectionScope.CurrentUser); }
                finally
                {
                    Array.Clear(bytes, 0, bytes.Length);
                    Array.Clear(buffer.GetBuffer(), 0, (int)buffer.Length);
                }
            }
            string next = path + ".new";
            try
            {
                using (var output = File.Open(next, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(encrypted, 0, encrypted.Length);
                    output.Flush(true);
                }
                if (File.Exists(path)) File.Replace(next, path, null);
                else File.Move(next, path);
            }
            finally { File.Delete(next); }
        }

        public void Dispose() { owner.Dispose(); }
    }
}
