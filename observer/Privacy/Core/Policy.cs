using System;
using System.Collections.Generic;
using System.Linq;

namespace IMHelper.Privacy
{
    internal static class Policy
    {
        internal static IEnumerable<PrivacyModule> Modules(PrivacyTarget target)
        {
            target.Validate();
            if (target.Kind == PrivacyTargetKind.Plugin)
                return new[] { PrivacyModule.Plugins, PrivacyModule.Weixin };
            if (target.Kind == PrivacyTargetKind.Account)
                return Enum.GetValues(typeof(PrivacyModule)).Cast<PrivacyModule>();
            var modules = new List<PrivacyModule> { PrivacyModule.Memory, PrivacyModule.Decisions, PrivacyModule.Context };
            if (!target.Group) modules.Add(PrivacyModule.Learning);
            return modules;
        }

        private static bool Allowed(PrivacyModule module, ArtifactKind kind)
        {
            switch (module)
            {
                case PrivacyModule.Memory:
                    return kind == ArtifactKind.Archive || kind == ArtifactKind.Profile ||
                        kind == ArtifactKind.Summary || kind == ArtifactKind.MemoryIndex;
                case PrivacyModule.Decisions:
                    return kind == ArtifactKind.Draft || kind == ArtifactKind.PendingText || kind == ArtifactKind.EvidenceCopy;
                case PrivacyModule.Context:
                    return kind == ArtifactKind.PrivateIndex || kind == ArtifactKind.Cache ||
                        kind == ArtifactKind.Reference || kind == ArtifactKind.Binding;
                case PrivacyModule.Learning:
                    return kind == ArtifactKind.Sample || kind == ArtifactKind.Style || kind == ArtifactKind.Evaluation;
                case PrivacyModule.Replies:
                case PrivacyModule.Moments: return kind == ArtifactKind.Cache;
                case PrivacyModule.Plugins:
                case PrivacyModule.Weixin: return kind == ArtifactKind.AuthorizationCache;
                default: return false;
            }
        }

        internal static bool ValidCloud(PrivacyTarget target, IEnumerable<CloudRecord> cloud)
        {
            var keys = new HashSet<Tuple<Guid, CloudKind, Guid>>();
            return cloud != null && cloud.All(record => record != null && target.SameAs(record.Owner) &&
                record.Version != Guid.Empty && record.Resource != Guid.Empty && Enum.IsDefined(typeof(CloudKind), record.Kind) &&
                Enum.IsDefined(typeof(CloudCleanupState), record.State) &&
                (record.State != CloudCleanupState.Confirmed || record.Receipt != Guid.Empty) &&
                keys.Add(Tuple.Create(record.Version, record.Kind, record.Resource)));
        }

        internal static bool Validate(PrivacyTarget target, PrivacyModule module, CleanupInventory snapshot)
        {
            var ids = new HashSet<Tuple<ArtifactKind, Guid>>();
            return snapshot != null && snapshot.Module == module && target.SameAs(snapshot.Target) &&
                snapshot.Revision != Guid.Empty && snapshot.Artifacts.All(item => item != null && target.SameAs(item.Owner) &&
                    Allowed(module, item.Kind) && item.Id != Guid.Empty && ids.Add(Tuple.Create(item.Kind, item.Id))) &&
                ValidCloud(target, snapshot.Cloud);
        }
    }
}
