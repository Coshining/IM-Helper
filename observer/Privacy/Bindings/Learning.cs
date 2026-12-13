#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IMHelper.Learning;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        internal readonly LearningAccess LearningSessions = new LearningAccess();

        partial void BindLearningPrivacy(IPrivacyRegistration registry)
        {
            var source = new LearningSource(LearningScope.LocalRoot, () => Path.GetFullPath("logs"));
            registry.Register(new LearningCleaner(source), new LearningInventory(source));
            RegisterPrivacyDrain(PrivacyModule.Learning, target => LearningSessions.Drain(owner => target.Covers(owner.Drill ?
                PrivacyTarget.ForDrill(owner.Plugin, owner.Account, owner.Contact) : PrivacyTarget.ForSession(owner.Plugin, owner.Account, owner.Contact))));
        }
    }

    internal sealed class LearningSource
    {
        readonly Func<string> root, logs;

        internal LearningSource(Func<string> root, Func<string> logs)
        {
            this.root = root; this.logs = logs;
        }

        internal static bool Supports(PrivacyTarget target)
        {
            return target != null && !target.Group && (target.Kind == PrivacyTargetKind.Session || target.Kind == PrivacyTargetKind.Drill);
        }

        internal Journal Open(PrivacyTarget target)
        {
            if (!Supports(target)) return null;
            target.Validate();
            var scope = new LearningScope(target.PluginId, target.Account, target.Contact, target.Synthetic);
            string directory = root();
            var store = new Journal(directory, logs(), scope);
            return HasUnknown(directory, scope) ? null : store;
        }

        static bool Present(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        static bool HasUnknown(string directory, LearningScope scope)
        {
            string name = Journal.Partition(scope.Account, scope.Contact) + ".bin";
            string legacy = Path.Combine(directory, name);
            return (!scope.Drill && (Present(legacy) || Present(legacy + ".tmp"))) ||
                Present(Path.Combine(scope.DirectoryFor(directory), name + ".tmp"));
        }

        internal CleanupInventory Read(PrivacyTarget target, Journal store)
        {
            if (store == null || HasUnknown(root(), store.Scope)) return null;
            store.Refresh();
            var state = store.State;
            var artifacts = new List<OwnedArtifact>();
            var cloud = new List<CloudRecord>();
            if (!store.Exists)
            {
                if (state.Revision != null) return null;
                return new CleanupInventory(target, PrivacyModule.Learning, Identifier(target.ScopeKey() + ":empty"), artifacts, cloud);
            }
            Guid revision;
            if (!Guid.TryParseExact(state.Revision, "N", out revision) || revision == Guid.Empty) return null;
            foreach (var archived in state.Archives)
            {
                if (!store.Scope.Matches(archived.Owner) || archived.ArchivedAt == null || string.IsNullOrEmpty(archived.Version)) return null;
                AddCloud(cloud, archived);
            }
            if (state.Version == null)
            {
                if (state.Owner != null || state.Archives.Count == 0 || state.Card != null || state.Items.Count != 0 ||
                    state.Trials.Count != 0 || state.Cleanup != null || state.Training != null || state.Validation != null ||
                    state.TaskId != null || state.Deployment != null || state.Model != null || state.Pending != null) return null;
            }
            else
            {
                if (!store.Scope.Matches(state.Owner) || state.Version.Length != 64) return null;
                var owner = FromRecord(state.Owner);
                if (!owner.SameAs(target)) return null;
                var batch = state.Cleanup;
                if (!state.Revoked)
                {
                    if (state.Cleanup != null || state.Items.Count == 0 || state.Card == null ||
                        state.Version != IMHelper.Learning.Privacy.Hash(Convert.ToBase64String(Bailian.Json(state.Items)))) return null;
                    AddArtifact(artifacts, owner, state.Owner.Batch, ArtifactKind.Sample);
                    AddArtifact(artifacts, owner, state.Owner.Batch, ArtifactKind.Style);
                    if (state.Trials.Count != 0 || state.Baseline != null) AddArtifact(artifacts, owner, state.Owner.Batch, ArtifactKind.Evaluation);
                    batch = new CleanupBatch { Owner = state.Owner, Version = state.Version };
                    batch.Sync(state);
                }
                else if (state.Items.Count != 0 || state.Card != null || state.Trials.Count != 0 || state.Active != Workflow.Base ||
                    state.Baseline != null || state.Source != null || state.Prior != null) return null;
                if (batch == null || !store.Scope.Matches(batch.Owner) || batch.Owner.Batch != state.Owner.Batch ||
                    batch.Version != state.Version) return null;
                AddCloud(cloud, batch);
            }
            return new CleanupInventory(target, PrivacyModule.Learning, revision, artifacts, cloud);
        }

        static PrivacyTarget FromRecord(Ownership owner)
        {
            return owner.Drill ? PrivacyTarget.ForDrill(owner.Plugin, owner.Account, owner.Contact) :
                PrivacyTarget.ForSession(owner.Plugin, owner.Account, owner.Contact);
        }

        static Guid Identifier(string value)
        {
            return Guid.ParseExact(IMHelper.Learning.Privacy.Hash(value).Substring(0, 32), "N");
        }

        static void AddArtifact(List<OwnedArtifact> output, PrivacyTarget owner, Guid batch, ArtifactKind kind)
        {
            output.Add(new OwnedArtifact(owner, kind, Identifier(batch + ":local:" + kind)));
        }

        static void AddCloud(List<CloudRecord> output, CleanupBatch batch)
        {
            var owner = FromRecord(batch.Owner);
            foreach (var item in batch.Items)
            {
                CloudKind kind;
                switch (item.Step)
                {
                    case CleanupStep.EndJob: case CleanupStep.JobRecord: kind = CloudKind.Task; break;
                    case CleanupStep.StopService: case CleanupStep.Deployment: kind = CloudKind.Deployment; break;
                    case CleanupStep.Model: kind = CloudKind.Model; break;
                    case CleanupStep.ValidationFile: case CleanupStep.TrainingFile: kind = CloudKind.File; break;
                    default: throw new InvalidDataException();
                }
                if (item.Resource == null) kind = CloudKind.UnknownRequest;
                string key = batch.Owner.Batch + ":cloud:" + item.Step;
                Guid receipt = Guid.Empty;
                var status = CloudCleanupState.Pending;
                if (item.Status == CleanupStatus.ManualPending || item.Status == CleanupStatus.Pending) status = CloudCleanupState.Requested;
                else if (item.Status == CleanupStatus.Confirmed && item.Operational && item.Resource != null && item.Readback != Guid.Empty)
                {
                    status = CloudCleanupState.Confirmed;
                    receipt = item.Readback;
                }
                else if (item.Status == CleanupStatus.Manual || item.Status == CleanupStatus.Failed || item.Status == CleanupStatus.Verified)
                    status = CloudCleanupState.ManualRequired;
                output.Add(new CloudRecord(owner, batch.Owner.Batch, kind, Identifier(key), status, receipt));
            }
        }
    }

    internal sealed class LearningInventory : IPrivacyInventory
    {
        readonly LearningSource source;
        internal LearningInventory(LearningSource source) { this.source = source; }
        public PrivacyModule Module { get { return PrivacyModule.Learning; } }
        public CleanupInventory Read(PrivacyTarget target)
        {
            return source.Read(target, source.Open(target));
        }
    }

    internal sealed class LearningCleaner : IPrivacyCleaner
    {
        readonly LearningSource source;
        internal LearningCleaner(LearningSource source) { this.source = source; }
        public PrivacyModule Module { get { return PrivacyModule.Learning; } }
        public bool Supports(PrivacyTarget target) { return LearningSource.Supports(target); }

        public void Clean(CleanupExecutionContext context)
        {
            context.Stop.ThrowIfCancellationRequested();
            var store = source.Open(context.Target);
            Workflow.Require(store != null && context.TicketId != Guid.Empty, "缺少学习归属或清理凭证。");
            store.Locked(() => {
                var fresh = source.Read(context.Target, store);
                Workflow.Require(fresh != null && fresh.Revision == context.Revision && fresh.Artifacts.Count == context.Artifacts.Count &&
                    fresh.Artifacts.All(item => context.Artifacts.Count(expected => expected.Id == item.Id && expected.Kind == item.Kind &&
                        item.Owner.SameAs(expected.Owner)) == 1), "归属、版本或清单变化，停止清理。");
                if (fresh.Artifacts.Count == 0) return;
                new Workflow(store).DisableVersion();
                context.Stop.ThrowIfCancellationRequested();
                store.Commit("隐私清理停用版本");
            });
        }
    }
}
#endif
