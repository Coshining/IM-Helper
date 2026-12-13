#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void BindRepliesPrivacy(IPrivacyRegistration registry)
        {
            var adapter = Replies as DesktopReplies;
            if (adapter == null) return;
            var source = new RepliesSource(adapter, DesktopReplies.ReplyDirectory);
            registry.Register(new RepliesCleaner(source), new RepliesInventory(source));
            RegisterPrivacyDrain(PrivacyModule.Replies, target => Replies == adapter && source.Revoke(target));
        }
    }

    internal sealed class RepliesSource
    {
        private readonly DesktopReplies adapter;
        private readonly Func<string> directory;
        private readonly List<PrivacyTarget> denied = new List<PrivacyTarget>();
        private readonly object inventory = new object();

        internal RepliesSource(DesktopReplies adapter, Func<string> directory)
        {
            this.adapter = adapter;
            this.directory = directory;
            adapter.Access = owner => {
                lock (denied) return new CancellationToken(denied.Any(target => Matches(target, owner)));
            };
        }

        private static bool Matches(PrivacyTarget target, ReplyOwner owner)
        {
            if (target.PluginId != owner.Plugin) return false;
            var exact = owner.Group ? PrivacyTarget.ForGroup(owner.Plugin, owner.Account, owner.Contact) :
                PrivacyTarget.ForSession(owner.Plugin, owner.Account, owner.Contact);
            return target.Covers(exact);
        }

        internal bool Revoke(PrivacyTarget target)
        {
            target.Validate();
            if (target.Synthetic) return true;
            lock (denied) if (!denied.Any(item => item.Covers(target))) denied.Add(target);
            return adapter.DrainReplies(owner => Matches(target, owner), true);
        }

        internal CleanupInventory Snapshot(PrivacyTarget target)
        {
            if (target == null || target.Kind != PrivacyTargetKind.Account) return null;
            target.Validate();
            lock (inventory)
            {
                if (!adapter.DrainReplies(owner => Matches(target, owner), false)) return null;
                string root = directory();
                if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root)) return null;
                try
                {
                    if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return null;
                    foreach (string entry in Directory.GetFileSystemEntries(root))
                    {
                        if ((File.GetAttributes(entry) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                            !Regex.IsMatch(Path.GetFileName(entry), @"\A[A-F0-9]{64}\.dat(?:\.tmp)?\z")) return null;
                    }
                }
                catch (DirectoryNotFoundException) { }
                catch (FileNotFoundException) { if (Directory.Exists(root)) return null; }
                var revision = new Guid(target.ScopeKey().Substring(0, 32));
                return new CleanupInventory(target, PrivacyModule.Replies, revision, new OwnedArtifact[0], new CloudRecord[0]);
            }
        }

        internal void Verify(CleanupExecutionContext context)
        {
            lock (inventory)
            {
                context.Stop.ThrowIfCancellationRequested();
                var snapshot = Snapshot(context.Target);
                if (snapshot == null || context.Artifacts.Count != 0 || snapshot.Revision != context.Revision)
                    throw new InvalidOperationException("没有可证明归属的回复缓存，禁止清除共享配置和账本。");
            }
        }
    }

    internal sealed class RepliesInventory : IPrivacyInventory
    {
        private readonly RepliesSource source;
        internal RepliesInventory(RepliesSource source) { this.source = source; }
        public PrivacyModule Module { get { return PrivacyModule.Replies; } }
        public CleanupInventory Read(PrivacyTarget target) { return source.Snapshot(target); }
    }

    internal sealed class RepliesCleaner : IPrivacyCleaner
    {
        private readonly RepliesSource source;
        internal RepliesCleaner(RepliesSource source) { this.source = source; }
        public PrivacyModule Module { get { return PrivacyModule.Replies; } }
        public bool Supports(PrivacyTarget target) { return target != null && target.Kind == PrivacyTargetKind.Account; }
        public void Clean(CleanupExecutionContext context) { source.Verify(context); }
    }

#if REPLIES_CHECK
    internal static class ReplyPrivacyChecks
    {
        internal static int Run(string directory)
        {
            var modules = new DesktopModules();
            var registry = new PrivacyRegistry();
            modules.BindPrivacy(registry);
            var pair = registry.Find(PrivacyModule.Replies);
            if (pair == null || ReferenceEquals(pair.Inventory, pair.Cleaner)) throw new InvalidOperationException();
            string folder = Path.Combine(directory, "privacy-fixture");
            Directory.CreateDirectory(folder);
            var adapter = new DesktopReplies(modules.Enrich, account => { throw new InvalidOperationException(); },
                (owner, plan, token) => { throw new InvalidOperationException(); });
            var source = new RepliesSource(adapter, () => folder);
            var inventory = new RepliesInventory(source);
            var cleaner = new RepliesCleaner(source);
            var target = PrivacyTarget.ForAccount("plugin", "fixture");
            var chat = PrivacyTarget.ForSession("plugin", "fixture", "contact");
            var file = Path.Combine(folder, new string('A', 64) + ".dat");
            File.WriteAllText(file, "synthetic-ledger");
            var snapshot = inventory.Read(target);
            if (snapshot == null || snapshot.Artifacts.Count != 0 || cleaner.Supports(chat)) throw new InvalidOperationException();
            cleaner.Clean(new CleanupExecutionContext(snapshot, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None));
            if (File.ReadAllText(file) != "synthetic-ledger") throw new InvalidOperationException();
            var forged = new CleanupInventory(target, PrivacyModule.Replies, snapshot.Revision,
                new[] { new OwnedArtifact(target, ArtifactKind.Cache, Guid.NewGuid()) }, new CloudRecord[0]);
            bool rejected = false;
            try { cleaner.Clean(new CleanupExecutionContext(forged, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None)); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException();
            File.WriteAllText(Path.Combine(folder, "unknown-cache"), "fixture");
            if (inventory.Read(target) != null) throw new InvalidOperationException();
            using (var stop = new CancellationTokenSource())
            {
                var scope = new DesktopScope("fixture", "contact", false, false, stop.Token);
                var turn = new DesktopTurn(scope, IntPtr.Zero, 1, null, stop.Token, false) {
                    Identity = new VerifiedIdentity("plugin", scope.Account, scope.Contact, false, "", 1, 1, 1, stop.Token, () => true)
                };
                using (var activity = adapter.Track(turn))
                {
                    if (!source.Revoke(PrivacyTarget.ForSession("other", "fixture", "contact")) ||
                        !source.Revoke(PrivacyTarget.ForGroup("plugin", "fixture", "contact")) ||
                        !source.Revoke(PrivacyTarget.ForDrill("plugin", "fixture", "contact")) || activity.Stop.IsCancellationRequested)
                        throw new InvalidOperationException();
                    if (source.Revoke(chat) || !activity.Stop.IsCancellationRequested) throw new InvalidOperationException();
                }
                if (!source.Revoke(chat) || !adapter.Access(new ReplyOwner(turn.Identity)).IsCancellationRequested)
                    throw new InvalidOperationException();
            }
            return 8;
        }
    }
#endif
}
#endif
