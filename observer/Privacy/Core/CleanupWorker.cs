using System;
using System.Linq;

namespace IMHelper.Privacy
{
    internal sealed class CleanupWorker
    {
        private readonly PrivacyRegistry registry;
        private readonly Callbacks calls;
        private readonly Action<Obligation> save;

        internal CleanupWorker(PrivacyRegistry registry, Callbacks calls, Action<Obligation> save)
        {
            this.registry = registry; this.calls = calls; this.save = save;
        }

        internal CleanupFailure Probe(PrivacyModule module, PrivacyTarget target)
        {
            var pair = registry.Find(module);
            if (pair == null) return CleanupFailure.Missing;
            bool supported;
            var failure = calls.Invoke((int)module, token => pair.Supports(module, target), out supported);
            if (failure != CleanupFailure.None) return failure;
            return supported ? CleanupFailure.None : CleanupFailure.Unsupported;
        }

        private static bool SameResource(CloudRecord left, CloudRecord right)
        {
            return left.Version == right.Version && left.Kind == right.Kind && left.Resource == right.Resource;
        }

        private CleanupFailure Read(Obligation job, ModuleEntry item, out CleanupInventory snapshot)
        {
            snapshot = null;
            var failure = Probe(item.Module, job.Target);
            if (failure != CleanupFailure.None) return failure;
            var inventory = registry.Find(item.Module).Inventory;
            failure = calls.Invoke((int)item.Module, token => inventory.Read(job.Target), out snapshot);
            if (failure != CleanupFailure.None) return failure;
            if (!Policy.Validate(job.Target, item.Module, snapshot)) return CleanupFailure.Ownership;

            var records = snapshot.Cloud;
            bool lost = item.Cloud.Any(prior => prior.State != CloudCleanupState.Confirmed &&
                !records.Any(current => SameResource(current, prior)));
            foreach (var current in records)
            {
                int index = item.Cloud.FindIndex(prior => SameResource(current, prior));
                if (index < 0) item.Cloud.Add(current);
                else item.Cloud[index] = current;
            }
            item.CloudFailure = lost ? CleanupFailure.CloudEvidence : CleanupFailure.None;
            return CleanupFailure.None;
        }

        internal void Refresh(Obligation job, ModuleEntry item)
        {
            CleanupInventory snapshot;
            var failure = Read(job, item, out snapshot);
            if (failure != CleanupFailure.None) item.CloudFailure = failure;
            else if (item.State == CleanupState.Verified && snapshot.Artifacts.Count != 0)
            {
                item.Fail(CleanupFailure.Residual);
                job.LocalCompletedUtc = null;
            }
            save(job);
        }

        internal void Run(Obligation job, ModuleEntry item, DateTimeOffset now)
        {
            item.State = CleanupState.Running;
            item.Failure = CleanupFailure.None;
            item.Attempts++;
            item.LastAttemptUtc = now;
            save(job);
            CleanupInventory before;
            var failure = Read(job, item, out before);
            if (failure == CleanupFailure.None && before.Artifacts.Count > 0)
            {
                save(job);
                var cleaner = registry.Find(item.Module).Cleaner;
                bool invoked;
                failure = calls.Invoke((int)item.Module, token => {
                    if (cleaner.Module != item.Module || !cleaner.Supports(job.Target)) return false;
                    token.ThrowIfCancellationRequested();
                    cleaner.Clean(new CleanupExecutionContext(before, job.Id, job.ConfirmedUtc, token));
                    return true;
                }, out invoked);
                if (failure == CleanupFailure.None && !invoked) failure = CleanupFailure.Unsupported;
                if (failure == CleanupFailure.None)
                {
                    CleanupInventory after;
                    failure = Read(job, item, out after);
                    if (failure == CleanupFailure.None && after.Artifacts.Count != 0) failure = CleanupFailure.Residual;
                }
            }
            if (failure == CleanupFailure.None) item.State = CleanupState.Verified;
            else item.Fail(failure);
            save(job);
        }
    }
}
