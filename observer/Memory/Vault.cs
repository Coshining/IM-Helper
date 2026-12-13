using System;
using System.IO;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Xml;

namespace IMHelper.Memory
{
    [DataContract]
    internal sealed partial class Archive
    {
        [DataMember] internal string Title, LocalId, Plugin, Account;
        [DataMember] internal ChatKind Kind;
        [DataMember] internal Guid Revision = Guid.NewGuid();
        [DataMember] internal int Format = 1;

        internal Archive(Binding binding)
        {
            Title = binding.Title;
            LocalId = binding.LocalId;
            Plugin = binding.Scope.Plugin;
            Account = binding.Scope.Account;
            Kind = binding.Scope.Kind;
        }
    }

    internal sealed class Vault : IDisposable
    {
        readonly string directory;
        readonly FileStream owner;
        readonly DataContractSerializer codec = new DataContractSerializer(typeof(Archive));

        static string UserDirectory(string root)
        {
            using (var user = WindowsIdentity.GetCurrent())
                return Path.Combine(Path.GetFullPath(Require.Text(root)), user.User.Value);
        }

        internal static bool Exists(string root, string key)
        {
            return File.Exists(Path.Combine(UserDirectory(root), key + ".imh"));
        }

        internal Vault(string root, bool recoverPending = true)
        {
            directory = UserDirectory(root);
            Directory.CreateDirectory(directory);
            owner = File.Open(Path.Combine(directory, "memory.lock"), FileMode.OpenOrCreate,
                              FileAccess.ReadWrite, FileShare.None);
            try
            {
                if (recoverPending)
                    foreach (string file in Directory.GetFiles(directory, "*.imh.pending")) File.Delete(file);
            }
            catch { Dispose(); throw; }
        }

        internal string[] Files() { return Directory.GetFiles(directory, "*.imh"); }
        internal bool HasPending(string key)
        {
            return Directory.GetFiles(directory, key + ".imh.pending").Length != 0;
        }
        string Location(string key) { return Path.Combine(directory, key + ".imh"); }
        internal void Delete(string key) { File.Delete(Location(key)); }
        public void Dispose() { owner.Dispose(); }

        static byte[] Entropy(string key) { return Encoding.UTF8.GetBytes("IMHelper.Memory/1/" + key); }

        internal Archive Read(string key)
        {
            byte[] encrypted;
            try { encrypted = File.ReadAllBytes(Location(key)); }
            catch (FileNotFoundException) { return null; }
            return Unprotect(key, encrypted);
        }

        internal Archive Unprotect(string key, byte[] encrypted)
        {
            var bytes = ProtectedData.Unprotect(encrypted, Entropy(key), DataProtectionScope.CurrentUser);
            try
            {
                using (var reader = XmlDictionaryReader.CreateBinaryReader(bytes, XmlDictionaryReaderQuotas.Max))
                {
                    var data = (Archive)codec.ReadObject(reader);
                    if (data.Format != 1 || new ChatScope(data.Plugin, data.Account, data.Kind).Key(data.LocalId) != key)
                        throw new InvalidDataException("会话或版本不一致");
                    return data;
                }
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        internal byte[] Protect(string key, Archive data)
        {
            using (var buffer = new MemoryStream())
            {
                try
                {
                    using (var writer = XmlDictionaryWriter.CreateBinaryWriter(buffer, null, null, false))
                        codec.WriteObject(writer, data);
                    byte[] bytes = buffer.ToArray();
                    try { return ProtectedData.Protect(bytes, Entropy(key), DataProtectionScope.CurrentUser); }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                }
                finally { Array.Clear(buffer.GetBuffer(), 0, (int)buffer.Length); }
            }
        }

        internal void Save(string key, Archive data)
        {
            string path = Location(key), pending = path + ".pending";
            byte[] payload = Protect(key, data);
            try
            {
                using (var output = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(payload, 0, payload.Length);
                    output.Flush(true);
                }
                if (File.Exists(path)) Replace(pending, path);
                else File.Move(pending, path);
            }
            finally { File.Delete(pending); }
        }

        static void Replace(string pending, string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { File.Replace(pending, path, null); return; }
                catch (IOException error)
                {
                    int code = error.HResult & 0xffff;
                    if (attempt >= 5 || (code != 32 && code != 1175)) throw;
                    Thread.Sleep(10 << attempt);
                }
            }
        }
    }
}
