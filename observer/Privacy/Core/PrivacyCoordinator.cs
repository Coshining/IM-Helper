using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IMHelper.Privacy
{
    public sealed class PrivacyCoordinator : IDisposable
    {
        private readonly object gate = new object();
        private readonly Ledger ledger;
        private readonly string logs;
        private readonly IPrivacyRevoker revoker;
        private readonly Func<DateTimeOffset> clock;
        private readonly Callbacks calls;
        private readonly CleanupWorker worker;
        private readonly Dictionary<string, Obligation> jobs = new Dictionary<string, Obligation>();
        private readonly Dictionary<string, CleanupDraft> drafts = new Dictionary<string, CleanupDraft>();
        private readonly Dictionary<PrivacyTarget, CancellationTokenSource> tokens =
            new Dictionary<PrivacyTarget, CancellationTokenSource>();
        private bool disposed, faulted;
        private int busy;

        public PrivacyCoordinator(string directory, string logsDirectory, IPrivacyRevoker revoker, PrivacyRegistry registry)
            : this(directory, logsDirectory, revoker, registry, () => DateTimeOffset.UtcNow, 5000) { }

        internal PrivacyCoordinator(string directory, string logsDirectory, IPrivacyRevoker revoker, PrivacyRegistry registry,
            Func<DateTimeOffset> utcNow, int timeoutMs)
        {
            if (registry == null || utcNow == null) throw new ArgumentNullException();
            logs = logsDirectory; this.revoker = revoker; clock = utcNow;
            calls = new Callbacks(timeoutMs);
            worker = new CleanupWorker(registry, calls, Save);
            ledger = new Ledger(directory);
            try
            {
                foreach (var job in ledger.Load())
                {
                    jobs.Add(job.Target.ScopeKey(), job);
                    foreach (var item in job.Items.Where(entry => entry.State == CleanupState.Running))
                        item.Fail(CleanupFailure.Interrupted);
                }
            }
            catch { ledger.Dispose(); throw; }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new InvalidOperationException("清理操作已在执行");
            if (disposed || faulted)
            {
                Leave();
                throw new InvalidOperationException("清理账本不可用，请暂停并核查");
            }
        }

        private void Leave() { Interlocked.Exchange(ref busy, 0); }

        private bool Allowed(PrivacyTarget target)
        {
            return target != null && !disposed && !faulted && !jobs.Values.Any(job => job.Target.Covers(target));
        }

        public bool CanAccess(PrivacyTarget exactTarget)
        {
            lock (gate) return Allowed(exactTarget);
        }

        public CancellationToken AccessToken(PrivacyTarget exactTarget)
        {
            lock (gate)
            {
                if (!Allowed(exactTarget)) return new CancellationToken(true);
                exactTarget.Validate();
                var existing = tokens.FirstOrDefault(pair => pair.Key.SameAs(exactTarget)).Value;
                if (existing != null) return existing.Token;
                var source = new CancellationTokenSource();
                tokens.Add(exactTarget, source);
                return source.Token;
            }
        }

        public CleanupDraft RequestCleanup(PrivacyTarget target)
        {
            Enter();
            try
            {
                string key = target.ScopeKey();
                if (jobs.ContainsKey(key)) throw new InvalidOperationException("已确认过该范围，请查看现有票据");
                return drafts[key] = new CleanupDraft(target);
            }
            finally { Leave(); }
        }

        public CleanupTicket ConfirmCleanup(Guid id, PrivacyTarget currentTarget, bool explicitYes)
        {
            Enter();
            try
            {
                var draft = drafts.Values.SingleOrDefault(value => value.Id == id);
                if (draft == null) throw new InvalidOperationException("确认已失效");
                string key = draft.Target.ScopeKey();
                drafts.Remove(key);
                if (!explicitYes || !draft.Target.SameAs(currentTarget)) throw new OperationCanceledException();
                var job = new Obligation(draft, clock());
                lock (gate) jobs.Add(key, job);
                try { Save(job); }
                catch { Cancel(job.Target); throw; }
                Process(job);
                return new CleanupTicket(job, clock());
            }
            finally { Leave(); }
        }

        private bool Cancel(PrivacyTarget target)
        {
            CancellationTokenSource[] affected;
            lock (gate) affected = tokens.Where(pair => target == null || target.Covers(pair.Key))
                .Select(pair => pair.Value).ToArray();
            bool ok = true;
            foreach (var source in affected)
            {
                bool cancelled;
                var outcome = calls.Invoke(-2, token => { source.Cancel(); return true; }, out cancelled);
                if (outcome != CleanupFailure.None || !cancelled) ok = false;
            }
            return ok;
        }

        private void Process(Obligation job)
        {
            if (job.LocalCompletedUtc.HasValue) return;
            if (job.Revocation != CleanupState.Verified)
            {
                bool cancelled = Cancel(job.Target), revoked = false;
                if (revoker == null) job.Revocation = CleanupState.NotIntegrated;
                else
                {
                    var result = calls.Invoke(-1, token => revoker.RevokeAndCancel(job.Target), out revoked);
                    job.Revocation = cancelled && revoked && result == CleanupFailure.None ?
                        CleanupState.Verified : CleanupState.Failed;
                }
                Save(job);
            }
            if (job.Revocation != CleanupState.Verified) return;
            foreach (var item in job.Items.Where(entry => entry.State != CleanupState.Verified))
                worker.Run(job, item, clock());
            if (job.Items.All(entry => entry.State == CleanupState.Verified)) job.LocalCompletedUtc = clock();
            Save(job);
        }

        private void Save(Obligation job)
        {
            var deadline = job.ConfirmedUtc.AddHours(24);
            job.Late |= job.LocalCompletedUtc.HasValue ? job.LocalCompletedUtc.Value > deadline : clock() >= deadline;
            try { ledger.Save(job); }
            catch
            {
                lock (gate) faulted = true;
                throw;
            }
            PrivacyLog.Write(logs, String.Format("id={0:N} revoke={1} remaining={2} late={3}", job.Id,
                job.Revocation, job.Items.Count(item => item.State != CleanupState.Verified), job.Late));
        }

        public void Recover()
        {
            Enter();
            try
            {
                foreach (var job in jobs.Values.OrderBy(value => value.ConfirmedUtc)) Process(job);
            }
            finally { Leave(); }
        }

        public CleanupTicket GetTicket(PrivacyTarget target)
        {
            Enter();
            try
            {
                Obligation job;
                return jobs.TryGetValue(target.ScopeKey(), out job) ? new CleanupTicket(job, clock()) : null;
            }
            finally { Leave(); }
        }

        public CleanupTicket RefreshCloud(PrivacyTarget target)
        {
            Enter();
            try
            {
                var job = jobs[target.ScopeKey()];
                if (job.Revocation != CleanupState.Verified) throw new InvalidOperationException("尚未核实撤销");
                foreach (var item in job.Items.Where(entry => entry.Cloud.Count > 0 || entry.CloudFailure != CleanupFailure.None))
                    worker.Refresh(job, item);
                return new CleanupTicket(job, clock());
            }
            finally { Leave(); }
        }

        public ModuleProgress[] GetIntegration(PrivacyTarget target)
        {
            Enter();
            try
            {
                return Policy.Modules(target).Select(module => {
                    var item = new ModuleEntry { Module = module };
                    var failure = worker.Probe(module, target);
                    if (failure != CleanupFailure.None) item.Fail(failure);
                    return new ModuleProgress(item);
                }).ToArray();
            }
            finally { Leave(); }
        }

        public void Dispose()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new InvalidOperationException("请先等待清理操作退出");
            try
            {
                if (disposed) return;
                lock (gate) disposed = true;
                try { Cancel(null); }
                finally { ledger.Dispose(); }
            }
            finally { Leave(); }
        }
    }
}
