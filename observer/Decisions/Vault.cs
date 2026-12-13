using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace IMHelper.Decisions
{
    [Serializable]
    internal sealed class Cursor
    {
        internal Stamp Latest { get; set; }
        internal long ClosedRound { get; set; }
        internal long SourcePosition { get; set; }
        internal string SourcePlugin { get; set; }
        private long closedPosition;
        internal bool Closed
        {
            get { return SourcePosition > 0 ? SourcePosition <= closedPosition : Latest.Round <= ClosedRound; }
        }
        internal bool Accepts(string plugin, long position)
        {
            return position > SourcePosition && !String.IsNullOrWhiteSpace(plugin) &&
                (SourcePosition == 0 || SourcePlugin == plugin);
        }
        internal void Close(Stamp target, long position)
        {
            if (position > 0) closedPosition = Math.Max(closedPosition, position);
            else ClosedRound = Math.Max(ClosedRound, target.Round);
        }
        internal Stage Status;
        internal List<Pending> Items = new List<Pending>();
        internal List<Operation> History = new List<Operation>();
        internal Operation Unsettled
        {
            get { return History.LastOrDefault(op => op.Status == Stage.Submitting || op.Status == Stage.Unknown ||
                (op.Status == Stage.Failed && !op.VerifiedNotSent)); }
        }
    }

    [Serializable]
    internal sealed class Ledger
    {
        internal string Account;
        internal Dictionary<string, Cursor> Chats = new Dictionary<string, Cursor>();
    }

    internal sealed class Vault : IDisposable
    {
        private readonly FileStream lease;
        private readonly string path;
        private readonly byte[] entropy;
        private readonly DataContractSerializer serializer = new DataContractSerializer(typeof(Ledger),
            null, Int32.MaxValue, false, false, null);
        internal readonly Ledger Data;
        internal bool Closed { get; private set; }

        internal static string Hash(string text)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(new UTF8Encoding(false, true).GetBytes(text))).Replace("-", "");
        }

        internal static string FilePath(string directory, string account)
        {
            return Path.Combine(Path.GetFullPath(directory), Hash(account) + ".dpapi");
        }

        internal Ledger ReadDisk()
        {
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), entropy, DataProtectionScope.CurrentUser);
            using (var stream = new MemoryStream(bytes)) return (Ledger)serializer.ReadObject(stream);
        }

        internal Vault(string directory, string account, DateTime now, bool maintenance = false)
        {
            if (String.IsNullOrWhiteSpace(account)) throw new ArgumentException("缺少账号");
            if (!maintenance) Directory.CreateDirectory(directory);
            path = FilePath(directory, account);
            entropy = Encoding.UTF8.GetBytes("IMHelper.Decisions.v1:" + account);
            lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                try { Data = ReadDisk(); }
                catch (FileNotFoundException) { if (maintenance) throw; Data = new Ledger { Account = account }; }
                if (Data.Account != account) throw new InvalidDataException("账号不匹配");
                if (maintenance) return;
                foreach (var cursor in Data.Chats.Values)
                {
                    if (cursor.Latest.Account != account) throw new InvalidDataException("会话账号不匹配");
                    Operation interrupted = cursor.Unsettled;
                    if (interrupted != null && interrupted.Status == Stage.Submitting)
                    {
                        interrupted.Status = cursor.Status = Stage.Unknown;
                        interrupted.FinishedUtc = now;
                    }
                    cursor.History.RemoveAll(op => op != interrupted && now - op.FinishedUtc >= TimeSpan.FromDays(30));
                    foreach (var item in cursor.Items.Where(item => now - item.CreatedUtc >= TimeSpan.FromDays(30)))
                    {
                        item.InitialTrigger = item.Trigger = item.Evidence = item.Suggested = item.Commitment = item.Missing = null;
                    }
                }
                Save();
            }
            catch { Dispose(); throw; }
        }

        internal void Save()
        {
            if (Closed) throw new ObjectDisposedException("Vault");
            try
            {
                byte[] encrypted;
                using (var stream = new MemoryStream())
                {
                    serializer.WriteObject(stream, Data);
                    encrypted = ProtectedData.Protect(stream.ToArray(), entropy, DataProtectionScope.CurrentUser);
                }
                string next = path + ".next";
                using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(encrypted, 0, encrypted.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) Replace(next);
                else File.Move(next, path);
            }
            catch { Dispose(); throw; }
        }

        private void Replace(string next)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { File.Replace(next, path, null); return; }
                catch (IOException error)
                {
                    int code = System.Runtime.InteropServices.Marshal.GetHRForException(error) & 65535;
                    if ((code != 1175 && code != 32) || attempt >= 5 || !File.Exists(path) || !File.Exists(next)) throw;
                    System.Threading.Thread.Sleep(5 << attempt);
                }
            }
        }

        public void Dispose() { Closed = true; lease.Dispose(); }
    }
}
