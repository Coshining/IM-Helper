using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace IMHelper.Privacy
{
    internal sealed class Ledger : IDisposable
    {
        private readonly string root;
        private readonly FileStream owner;
        private readonly DataContractSerializer codec = new DataContractSerializer(typeof(Obligation));

        internal Ledger(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory) || new Uri(directory).IsUnc)
                throw new ArgumentException("请选择独立本地目录");
            root = Directory.CreateDirectory(directory).FullName;
            owner = File.Open(Path.Combine(root, "privacy.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private static byte[] Entropy(string key) { return Encoding.ASCII.GetBytes("IMHelper.Privacy/1/" + key); }

        internal IEnumerable<Obligation> Load()
        {
            foreach (var pending in Directory.GetFiles(root, "*.privacy.pending"))
            {
                string path = Path.ChangeExtension(pending, null);
                var next = Read(pending, Path.GetFileNameWithoutExtension(path));
                if (File.Exists(path))
                {
                    var last = Read(path, next.Target.ScopeKey());
                    if (last.Id != next.Id || last.ConfirmedUtc != next.ConfirmedUtc) throw new InvalidDataException();
                    Replace(pending, path);
                }
                else File.Move(pending, path);
            }
            foreach (var file in Directory.GetFiles(root, "*.privacy"))
                yield return Read(file, Path.GetFileNameWithoutExtension(file));
        }

        private Obligation Read(string file, string key)
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy(key), DataProtectionScope.CurrentUser);
            try
            {
                using (var input = new MemoryStream(plain))
                {
                    var job = (Obligation)codec.ReadObject(input);
                    job.Check(key);
                    return job;
                }
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        internal void Save(Obligation job)
        {
            string key = job.Target.ScopeKey();
            job.Check(key);
            string path = Path.Combine(root, key + ".privacy"), pending = path + ".pending";
            byte[] encrypted;
            using (var buffer = new MemoryStream())
            {
                try
                {
                    codec.WriteObject(buffer, job);
                    byte[] plain = buffer.ToArray();
                    try { encrypted = ProtectedData.Protect(plain, Entropy(key), DataProtectionScope.CurrentUser); }
                    finally { Array.Clear(plain, 0, plain.Length); }
                }
                finally { Array.Clear(buffer.GetBuffer(), 0, (int)buffer.Length); }
            }
            using (var output = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(encrypted, 0, encrypted.Length);
                output.Flush(true);
            }
            if (File.Exists(path)) Replace(pending, path);
            else File.Move(pending, path);
        }

        private static void Replace(string pending, string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { File.Replace(pending, path, null); return; }
                catch (IOException error)
                {
                    int code = error.HResult & 65535;
                    if (attempt >= 5 || (code != 32 && code != 1175)) throw;
                    System.Threading.Thread.Sleep(10 << attempt);
                }
            }
        }

        public void Dispose() { owner.Dispose(); }
    }
}
