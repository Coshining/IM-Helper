using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace IMHelper.Learning
{
    public sealed class Record
    {
        public string Revision, Source, Version, Card, TaskId, Training, Validation, Model, Deployment;
        public string Stage = "待审核", Pending, Active = "基础", Prior, Baseline, Remote, DeploymentState;
        public string Month, Actual, Reason;
        public long Tokens, Generated, Started;
        public decimal MonthLimit, Reserved, TrainCost, Hourly, GenerationCost;
        public bool Revoked, CancelRequested, StopRequested;
        public List<Sample> Items = new List<Sample>();
        public List<Trial> Trials = new List<Trial>();
        public List<string> Events = new List<string>();
        public CleanupBatch Cleanup;
        public Ownership Owner;
        public Guid TaskReadback, ServiceReadback;
        public List<CleanupBatch> Archives = new List<CleanupBatch>();

        internal void EnsureCleanup()
        {
            if (Archives == null) Archives = new List<CleanupBatch>();
            if (!Revoked || Version == null || Cleanup != null) return;
            Cleanup = new CleanupBatch { Version = Version, Owner = Owner, RevokedAt = DateTimeOffset.Now.ToString("o") };
            Cleanup.Sync(this);
        }

        internal IEnumerable<Sample> Holdout { get { return Items.Where(item => item.Set == Samples.Hold).Take(50); } }
        internal bool Ready { get { return !Revoked && DeploymentState == "RUNNING" && !StopRequested && Deployment != null; } }
        internal decimal Estimate
        {
            get { return Items.Where(item => item.Set == Samples.Train).Sum(item => Encoding.UTF8.GetByteCount(item.Input + item.Reply) + 32) * .000006m; }
        }

        internal decimal RunningCost
        {
            get { return Started == 0 ? 0 : Math.Max(0, (decimal)(DateTime.UtcNow - new DateTime(Started)).TotalHours) * Hourly; }
        }

        internal void Reserve(decimal cost, decimal cap)
        {
            string month = DateTime.Now.ToString("yyyyMM");
            decimal used = Month == month ? Reserved : 0;
            Workflow.Require(cost > 0 && cap >= cost + used + Math.Max(0, RunningCost - Hourly), "超出本会话月预算，停止新请求；请单独停止并核实 MU。");
            Month = month; MonthLimit = cap; Reserved = cost + used;
        }
    }

    internal sealed class Journal
    {
        readonly string path, audit;
        readonly byte[] entropy;
        readonly string actor;
        readonly string correlation = Guid.NewGuid().ToString("N");
        internal Record State { get; private set; }
        internal LearningScope Scope { get; private set; }
        internal System.Threading.CancellationToken Stop { get; set; }
        internal bool Exists { get { return File.Exists(path); } }

        internal Journal(string root, string logs, LearningScope scope)
            : this(scope.DirectoryFor(root), logs, scope.Account, scope.Contact)
        {
            Scope = scope;
        }

        internal static string Partition(string account, string contact)
        {
            return Privacy.Hash(account.Length + ":" + account + contact);
        }

        internal Journal(string root, string logs, string account, string contact)
        {
            Workflow.Require(!String.IsNullOrWhiteSpace(account) && !String.IsNullOrWhiteSpace(contact), "先选定账号和单聊范围。");
            actor = Privacy.Hash(Environment.UserName + "\0" + account).Substring(0, 12);
            var scope = Partition(account, contact);
            entropy = Encoding.ASCII.GetBytes(scope);
            path = Path.Combine(root, scope + ".bin");
            audit = logs;
            Refresh();
        }

        Record Read()
        {
            byte[] encrypted;
            try { encrypted = File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return new Record(); }
            catch (DirectoryNotFoundException) { return new Record(); }
            var raw = ProtectedData.Unprotect(encrypted, entropy, DataProtectionScope.CurrentUser);
            using (var buffer = new MemoryStream(raw))
                return (Record)new DataContractJsonSerializer(typeof(Record)).ReadObject(buffer);
        }

        internal void Refresh() { Stop.ThrowIfCancellationRequested(); State = Read(); State.EnsureCleanup(); }

        internal void Archive()
        {
            State.Cleanup.ArchivedAt = DateTimeOffset.Now.ToString("o");
            State.Archives.Add(State.Cleanup);
            State = new Record { Revision = State.Revision, Events = State.Events, Archives = State.Archives,
                Reserved = State.Reserved, Month = State.Month, MonthLimit = State.MonthLimit };
            Save("逐项清理核验归档");
        }

        internal void Save(string action)
        {
            Locked(() => Commit(action));
        }

        internal void Locked(Action update)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                update();
        }

        internal void Commit(string action)
        {
                Stop.ThrowIfCancellationRequested();
                Directory.CreateDirectory(audit);
                Workflow.Require(State.Revision == Read().Revision, "另一个窗口已更改任务，请重新读取。");
                State.Revision = Guid.NewGuid().ToString("N");
                State.Events.Add(DateTimeOffset.Now.ToString("o") + " " + actor + " 私聊规则v1 " + action + " " + State.Version);
                byte[] data = ProtectedData.Protect(Bailian.Json(State), entropy, DataProtectionScope.CurrentUser);
                Stop.ThrowIfCancellationRequested();
                var tmp = path + ".tmp";
                using (var output = File.Create(tmp)) { output.Write(data, 0, data.Length); output.Flush(true); }
                Replace(tmp);
                var file = Path.Combine(audit, "learning-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                File.AppendAllText(file, DateTimeOffset.Now.ToString("o") + " " + correlation + " v1 " + action + Environment.NewLine);
                foreach (var old in Directory.EnumerateFiles(audit, "learning-????????.log"))
                    if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-14)) File.Delete(old);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string source, string destination, int flags);

        void Replace(string tmp)
        {
            const int replaceExisting = 1, writeThrough = 8;
            for (int attempt = 0; ; attempt++)
            {
                if (MoveFileEx(tmp, path, replaceExisting | writeThrough)) return;
                int code = Marshal.GetLastWin32Error();
                if ((code != 32 && code != 5) || attempt == 4) throw new System.ComponentModel.Win32Exception(code);
                System.Threading.Thread.Sleep(25 << attempt);
            }
        }
    }
}
