#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using IMHelper.Decisions;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void BindDecisionsPrivacy(IPrivacyRegistration registry)
        {
            registry.Register(new DecisionCleaner(DecisionsRouter), new DecisionInventory(DecisionsRouter));
            RegisterPrivacyDrain(PrivacyModule.Decisions, DecisionsRouter.RevokeDecisions);
        }
    }

    internal sealed class DecisionInventory : IPrivacyInventory
    {
        private readonly DecisionRouter router;
        public PrivacyModule Module { get { return PrivacyModule.Decisions; } }
        internal DecisionInventory(DecisionRouter router) { this.router = router; }

        public CleanupInventory Read(PrivacyTarget target)
        {
            if (!DecisionCleaner.Exact(target)) return null;
            return router.VisitDecisions(target, ledger => Snapshot(target, ledger), false);
        }

        private static Guid Fingerprint(byte[] data)
        {
            using (var hash = SHA256.Create()) return new Guid(hash.ComputeHash(data).Take(16).ToArray());
        }

        private static void Add(List<OwnedArtifact> list, PrivacyTarget owner, ArtifactKind kind, Guid id)
        {
            var bytes = id.ToByteArray().Concat(BitConverter.GetBytes((int)kind)).ToArray();
            list.Add(new OwnedArtifact(owner, kind, Fingerprint(bytes)));
        }

        internal static CleanupInventory Snapshot(PrivacyTarget target, Ledger ledger)
        {
            var artifacts = new List<OwnedArtifact>();
            Cursor cursor = null;
            if (ledger != null && ledger.Account != target.Account) return null;
            if (ledger != null && ledger.Chats.TryGetValue(target.Contact, out cursor))
            {
                if (cursor.Latest == null || cursor.Latest.Account != ledger.Account || cursor.Latest.Chat != target.Contact ||
                    cursor.Latest.Group != target.Group || cursor.SourcePlugin != target.PluginId) return null;
                var seen = new HashSet<Guid>();
                foreach (var item in cursor.Items)
                {
                    if (item.Target == null || item.Id == Guid.Empty || item.Revision <= 0 || !seen.Add(item.Id) ||
                        String.IsNullOrWhiteSpace(item.OwnerPlugin)) return null;
                    Stamp key = item.Target;
                    PrivacyTarget owner = item.OwnerSynthetic
                        ? PrivacyTarget.ForDrill(item.OwnerPlugin, key.Account, key.Chat, key.Group)
                        : key.Group ? PrivacyTarget.ForGroup(item.OwnerPlugin, key.Account, key.Chat)
                        : PrivacyTarget.ForSession(item.OwnerPlugin, key.Account, key.Chat);
                    if (!owner.SameAs(target)) return null;
                    Add(artifacts, owner, ArtifactKind.PendingText, item.Id);
                    if (item.Suggested != null) Add(artifacts, owner, ArtifactKind.Draft, item.Id);
                    if (item.Evidence != null) Add(artifacts, owner, ArtifactKind.EvidenceCopy, item.Id);
                }
            }
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                    writer.Write(target.ScopeKey());
                if (cursor != null) new DataContractSerializer(typeof(List<Pending>)).WriteObject(stream, cursor.Items);
                return new CleanupInventory(target, PrivacyModule.Decisions, Fingerprint(stream.ToArray()), artifacts,
                    new CloudRecord[0]);
            }
        }
    }

    internal sealed class DecisionCleaner : IPrivacyCleaner
    {
        private readonly DecisionRouter router;
        public PrivacyModule Module { get { return PrivacyModule.Decisions; } }
        internal DecisionCleaner(DecisionRouter router) { this.router = router; }
        public bool Supports(PrivacyTarget target) { return Exact(target); }

        internal static bool Exact(PrivacyTarget target)
        {
            return target != null && (target.Kind == PrivacyTargetKind.Session || target.Kind == PrivacyTargetKind.Group ||
                (target.Synthetic && target.PluginId == DecisionRouter.DrillPlugin));
        }

        public void Clean(CleanupExecutionContext context)
        {
            context.Stop.ThrowIfCancellationRequested();
            var target = context.Target;
            if (!Exact(target) || context.TicketId == Guid.Empty || context.Revision == Guid.Empty ||
                context.Artifacts.Any(entry => !target.SameAs(entry.Owner))) throw new InvalidOperationException();
            router.VisitDecisions(target, ledger =>
            {
                var snapshot = DecisionInventory.Snapshot(target, ledger);
                if (snapshot == null) throw new InvalidDataException("无法验证待办归属");
                if (snapshot.Artifacts.Count == 0) return false;
                if (context.Revision != snapshot.Revision || context.Artifacts.Count != snapshot.Artifacts.Count ||
                    snapshot.Artifacts.Any(actual => !context.Artifacts.Any(expected => actual.Id == expected.Id &&
                        actual.Kind == expected.Kind))) throw new InvalidOperationException("待办版本或清单已变化");
                context.Stop.ThrowIfCancellationRequested();
                ledger.Chats[target.Contact].Items.Clear();
                return true;
            }, true);
        }
    }

    internal sealed partial class DecisionRouter
    {
        internal TResult VisitDecisions<TResult>(PrivacyTarget target, Func<Ledger, TResult> visit, bool clean)
        {
            target.Validate();
            lock (accounts)
            {
                DecisionEngine engine;
                if (accounts.TryGetValue(Tuple.Create(target.Synthetic, target.Account), out engine))
                    return engine.Maintain(target.Contact, visit, clean);
                string directory = Path.Combine(root, target.Synthetic ? "demo" : "accounts");
                string path = Vault.FilePath(directory, target.Account);
                try { File.GetAttributes(path); }
                catch (FileNotFoundException) { return visit(null); }
                catch (DirectoryNotFoundException) { return visit(null); }
                using (var vault = new Vault(directory, target.Account, clock.UtcNow, true))
                {
                    TResult result = visit(vault.Data);
                    if (clean) vault.Save();
                    return result;
                }
            }
        }

        internal bool RevokeDecisions(PrivacyTarget target)
        {
            if (target == null) return false;
            target.Validate();
            bool revoked = true;
            DesktopAdapter[] active;
            lock (accounts) active = sessions.Values.ToArray();
            foreach (var adapter in active)
            {
                var view = adapter.BoundScope;
                if (view == null || target.Synthetic != view.Synthetic ||
                    (target.Kind != PrivacyTargetKind.Plugin && target.Account != view.Account) ||
                    (target.Contact.Length != 0 && (target.Contact != view.Contact || view.Group != target.Group))) continue;
                string plugin = adapter.BoundPlugin;
                if (String.IsNullOrWhiteSpace(plugin)) { revoked = false; continue; }
                var owner = view.Synthetic ? PrivacyTarget.ForDrill(plugin, view.Account, view.Contact, view.Group) :
                    view.Group ? PrivacyTarget.ForGroup(plugin, view.Account, view.Contact) :
                    PrivacyTarget.ForSession(plugin, view.Account, view.Contact);
                if (target.Covers(owner)) revoked &= adapter.RevokeForCleanup(plugin);
            }
            return revoked;
        }
    }
}
#endif
