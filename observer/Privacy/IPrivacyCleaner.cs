using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;

namespace IMHelper.Privacy
{
    public enum PrivacyModule { Memory, Decisions, Context, Learning, Replies, Moments, Plugins, Weixin }
    public enum ArtifactKind { Archive, Profile, Summary, MemoryIndex, Draft, PendingText, EvidenceCopy,
        PrivateIndex, Cache, Reference, Binding, Sample, Style, Evaluation, AuthorizationCache }
    public enum CloudKind { File, Task, Model, Deployment, UnknownRequest }
    public enum CloudCleanupState { Pending, Requested, ManualRequired, Confirmed }

    public interface IPrivacyRevoker
    {
        bool RevokeAndCancel(PrivacyTarget target);
    }

    public interface IPrivacyRegistration
    {
        void Register(IPrivacyCleaner cleaner, IPrivacyInventory inventory);
    }

    public interface IPrivacyCleaner
    {
        PrivacyModule Module { get; }
        bool Supports(PrivacyTarget target);
        void Clean(CleanupExecutionContext context);
    }

    public interface IPrivacyInventory
    {
        PrivacyModule Module { get; }
        CleanupInventory Read(PrivacyTarget target);
    }

    public sealed class OwnedArtifact
    {
        public readonly PrivacyTarget Owner;
        public readonly ArtifactKind Kind;
        public readonly Guid Id;

        public OwnedArtifact(PrivacyTarget owner, ArtifactKind kind, Guid id)
        { Owner = owner; Kind = kind; Id = id; }
    }

    [DataContract]
    public sealed class CloudRecord
    {
        [DataMember(IsRequired = true)] public PrivacyTarget Owner { get; private set; }
        [DataMember(IsRequired = true)] public Guid Version { get; private set; }
        [DataMember(IsRequired = true)] public CloudKind Kind { get; private set; }
        [DataMember(IsRequired = true)] public Guid Resource { get; private set; }
        [DataMember(IsRequired = true)] public CloudCleanupState State { get; private set; }
        [DataMember(IsRequired = true)] public Guid Receipt { get; private set; }

        public CloudRecord(PrivacyTarget owner, Guid version, CloudKind kind, Guid resource,
            CloudCleanupState state, Guid receipt = default(Guid))
        {
            Owner = owner; Version = version; Kind = kind; Resource = resource; State = state; Receipt = receipt;
        }
    }

    public sealed class CleanupInventory
    {
        public readonly PrivacyTarget Target;
        public readonly PrivacyModule Module;
        public readonly Guid Revision;
        public readonly ReadOnlyCollection<OwnedArtifact> Artifacts;
        public readonly ReadOnlyCollection<CloudRecord> Cloud;

        public CleanupInventory(PrivacyTarget target, PrivacyModule module, Guid revision,
            IEnumerable<OwnedArtifact> artifacts, IEnumerable<CloudRecord> cloud)
        {
            Target = target; Module = module; Revision = revision;
            Artifacts = Array.AsReadOnly(artifacts.ToArray()); Cloud = Array.AsReadOnly(cloud.ToArray());
        }
    }

    public sealed class CleanupExecutionContext
    {
        public readonly PrivacyTarget Target;
        public readonly Guid TicketId, Revision;
        public readonly DateTimeOffset ConfirmedUtc, DeadlineUtc;
        public readonly ReadOnlyCollection<OwnedArtifact> Artifacts;
        public readonly CancellationToken Stop;

        internal CleanupExecutionContext(CleanupInventory snapshot, Guid ticketId, DateTimeOffset confirmedUtc,
            CancellationToken stop)
        {
            Target = snapshot.Target; Revision = snapshot.Revision; TicketId = ticketId;
            Artifacts = snapshot.Artifacts; ConfirmedUtc = confirmedUtc; DeadlineUtc = confirmedUtc.AddHours(24); Stop = stop;
        }
    }
}
