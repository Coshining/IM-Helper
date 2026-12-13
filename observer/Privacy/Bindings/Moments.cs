#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IMHelper.Moments;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        readonly Dictionary<string, PrivacyTarget> deniedMoments = new Dictionary<string, PrivacyTarget>();

        partial void BindMomentsPrivacy(IPrivacyRegistration registry)
        {
            registry.Register(new MomentsCleaner(Vault.Root), new MomentsInventory(Vault.Root));
            RegisterPrivacyDrain(PrivacyModule.Moments, RevokeMomentsPrivacy);
            MomentsAllowed = (account, contact) => {
                var exact = contact == null ? PrivacyTarget.ForAccount("weixin", account) :
                    PrivacyTarget.ForSession("weixin", account, contact);
                lock (deniedMoments) return !deniedMoments.Values.Any(target => target.Covers(exact));
            };
        }

        internal bool RevokeMomentsPrivacy(PrivacyTarget target)
        {
            if (target == null) return false;
            target.Validate();
            if (target.PluginId != "weixin" || target.Synthetic || target.Group) return true;
            lock (deniedMoments) deniedMoments[target.ScopeKey()] = target;
            MomentsAccess[] grants;
            lock (momentsAccess) grants = momentsAccess.ToArray();
            bool cleared = true;
            foreach (var grant in grants)
            {
                try
                {
                    cleared &= grant.RevokeMatching(identity => !identity.Group && target.Covers(
                        PrivacyTarget.ForSession(identity.Plugin, identity.Account, identity.Contact)),
                        account => target.Covers(PrivacyTarget.ForAccount("weixin", account)));
                }
                catch (Exception) { cleared = false; }
            }
            return cleared;
        }
    }

    internal sealed class MomentsInventory : IPrivacyInventory
    {
        readonly Func<string> root;
        internal MomentsInventory(Func<string> root) { this.root = root; }
        public PrivacyModule Module { get { return PrivacyModule.Moments; } }

        internal static bool Supports(PrivacyTarget target)
        {
            return target != null && target.Kind == PrivacyTargetKind.Account && target.PluginId == "weixin";
        }

        public CleanupInventory Read(PrivacyTarget target)
        {
            if (!Supports(target)) return null;
            target.Validate();
            using (var store = new Vault(root(), target.Account)) return Inspect(target, store.Snapshot());
        }

        internal static CleanupInventory Inspect(PrivacyTarget target, Book book)
        {
            var caches = new List<OwnedArtifact>();
            if (book == null)
            {
                var empty = Guid.ParseExact(Vault.Hash("moments/empty/" + target.ScopeKey()).Substring(0, 32), "N");
                return new CleanupInventory(target, PrivacyModule.Moments, empty, caches, new CloudRecord[0]);
            }
            if (book.Version != 2 || book.Revision == Guid.Empty || book.OwnerPlugin != "weixin" ||
                String.IsNullOrWhiteSpace(book.OwnerAccount) || book.Rules == null || !book.Rules.Enabled ||
                book.Posts == null || book.Marks == null) return null;
            var owner = PrivacyTarget.ForAccount(book.OwnerPlugin, book.OwnerAccount);
            if (!target.SameAs(owner)) return null;
            var keys = new HashSet<Guid>();
            foreach (Post post in book.Posts)
            {
                Guid id;
                if (post == null || !Guid.TryParseExact(post.Key, "N", out id) || id == Guid.Empty || !keys.Add(id)) return null;
                if (post.Reason != null) caches.Add(new OwnedArtifact(owner, ArtifactKind.Cache, id));
            }
            return new CleanupInventory(owner, PrivacyModule.Moments, book.Revision, caches, new CloudRecord[0]);
        }
    }

    internal sealed class MomentsCleaner : IPrivacyCleaner
    {
        readonly Func<string> root;
        internal MomentsCleaner(Func<string> root) { this.root = root; }
        public PrivacyModule Module { get { return PrivacyModule.Moments; } }
        public bool Supports(PrivacyTarget target) { return MomentsInventory.Supports(target); }

        public void Clean(CleanupExecutionContext context)
        {
            if (context == null || !Supports(context.Target) || context.TicketId == Guid.Empty || context.Revision == Guid.Empty)
                throw new InvalidDataException();
            var target = context.Target;
            target.Validate();
            context.Stop.ThrowIfCancellationRequested();
            using (var store = new Vault(root(), target.Account))
            {
                var book = store.Snapshot();
                var snapshot = MomentsInventory.Inspect(target, book);
                if (snapshot == null || snapshot.Revision != context.Revision) throw new InvalidDataException();
                var available = new HashSet<Guid>(snapshot.Artifacts.Select(item => item.Id));
                var selected = new HashSet<Guid>();
                foreach (var item in context.Artifacts)
                {
                    if (item == null || !target.SameAs(item.Owner) || item.Kind != ArtifactKind.Cache ||
                        !available.Contains(item.Id) || !selected.Add(item.Id)) throw new InvalidDataException();
                }
                if (selected.Count == 0) return;
                foreach (var post in book.Posts)
                    if (selected.Contains(Guid.ParseExact(post.Key, "N"))) post.Reason = null;
                context.Stop.ThrowIfCancellationRequested();
                store.Write(book);
            }
        }
    }
}
#endif
