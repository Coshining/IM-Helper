using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.Serialization;

namespace IMHelper.Privacy
{
    public enum CleanupState { Pending, Running, NotIntegrated, Failed, Verified }
    public enum CleanupFailure { None, Missing, Unsupported, Callback, Timeout, Ownership, Residual, CloudEvidence, Interrupted }

    public sealed class CleanupDraft
    {
        public readonly Guid Id = Guid.NewGuid();
        public readonly PrivacyTarget Target;
        internal CleanupDraft(PrivacyTarget target) { Target = target; }
    }

    public sealed class ModuleProgress
    {
        public readonly PrivacyModule Module;
        public readonly CleanupState State;
        public readonly CleanupFailure Failure, CloudFailure;
        public readonly int Attempts;
        public readonly DateTimeOffset? LastAttemptUtc;
        public readonly ReadOnlyCollection<CloudRecord> Cloud;

        internal ModuleProgress(ModuleEntry entry)
        {
            Module = entry.Module; State = entry.State; Failure = entry.Failure; Attempts = entry.Attempts;
            CloudFailure = entry.CloudFailure; LastAttemptUtc = entry.LastAttemptUtc;
            Cloud = Array.AsReadOnly(entry.Cloud.ToArray());
        }

        public string Status
        {
            get
            {
                switch (State)
                {
                    case CleanupState.NotIntegrated: return "未接入";
                    case CleanupState.Failed: return "清理失败";
                    case CleanupState.Verified: return "本机已核验无残留";
                    case CleanupState.Running: return "核查中";
                    default: return "待处理";
                }
            }
        }
    }

    public sealed class CleanupTicket
    {
        public readonly Guid Id;
        public readonly PrivacyTarget Target;
        public readonly DateTimeOffset ConfirmedUtc, DeadlineUtc;
        public readonly DateTimeOffset? LocalCompletedUtc;
        public readonly CleanupState Revocation;
        public readonly bool DeadlineMissed, CloudPending;
        public readonly ReadOnlyCollection<ModuleProgress> Items;

        internal CleanupTicket(Obligation job, DateTimeOffset now)
        {
            Id = job.Id; Target = job.Target; ConfirmedUtc = job.ConfirmedUtc; DeadlineUtc = ConfirmedUtc.AddHours(24);
            Revocation = job.Revocation; LocalCompletedUtc = job.LocalCompletedUtc;
            DeadlineMissed = job.Late || (LocalCompletedUtc.HasValue ? LocalCompletedUtc.Value > DeadlineUtc : now >= DeadlineUtc);
            Items = Array.AsReadOnly(job.Items.Select(item => new ModuleProgress(item)).ToArray());
            CloudPending = Items.Any(item => item.CloudFailure != CleanupFailure.None ||
                item.Cloud.Any(record => record.State != CloudCleanupState.Confirmed));
        }
    }

    [DataContract]
    internal sealed class ModuleEntry
    {
        [DataMember(IsRequired = true)] internal PrivacyModule Module;
        [DataMember(IsRequired = true)] internal CleanupState State;
        [DataMember] internal CleanupFailure Failure, CloudFailure = CleanupFailure.None;
        [DataMember] internal int Attempts = 0;
        [DataMember] internal DateTimeOffset? LastAttemptUtc = null;
        [DataMember(IsRequired = true)] internal List<CloudRecord> Cloud = new List<CloudRecord>();

        internal void Fail(CleanupFailure reason)
        {
            State = reason == CleanupFailure.Missing || reason == CleanupFailure.Unsupported ?
                CleanupState.NotIntegrated : CleanupState.Failed;
            Failure = reason;
        }
    }

    [DataContract]
    internal sealed class Obligation
    {
        [DataMember(IsRequired = true)] internal int Format = 1;
        [DataMember(IsRequired = true)] internal Guid Id;
        [DataMember(IsRequired = true)] internal PrivacyTarget Target;
        [DataMember(IsRequired = true)] internal DateTimeOffset ConfirmedUtc;
        [DataMember(IsRequired = true)] internal CleanupState Revocation = CleanupState.Pending;
        [DataMember(IsRequired = true)] internal ModuleEntry[] Items;
        [DataMember] internal DateTimeOffset? LocalCompletedUtc = null;
        [DataMember] internal bool Late = false;

        internal Obligation(CleanupDraft draft, DateTimeOffset now)
        {
            Target = draft.Target; Id = draft.Id; ConfirmedUtc = now;
            Items = Policy.Modules(Target).Select(module => new ModuleEntry { Module = module }).ToArray();
        }

        internal void Check(string key)
        {
            if (Format != 1 || Id == Guid.Empty || Target == null || Target.ScopeKey() != key ||
                ConfirmedUtc == default(DateTimeOffset) || !Enum.IsDefined(typeof(CleanupState), Revocation) ||
                Items == null || !Items.Select(item => item.Module).SequenceEqual(Policy.Modules(Target)) ||
                Items.Any(item => !Enum.IsDefined(typeof(CleanupState), item.State) || !Policy.ValidCloud(Target, item.Cloud)) ||
                (LocalCompletedUtc.HasValue && (Revocation != CleanupState.Verified || Items.Any(item => item.State != CleanupState.Verified))))
                throw new System.IO.InvalidDataException("隐私清理账本校验失败");
        }
    }
}
