#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Linq;
using IMHelper.Context;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void BindContextPrivacy(IPrivacyRegistration registry)
        {
            var source = new ContextSource(knowledgeBridge);
            registry.Register(new ContextCleaner(source), new ContextInventory(source));
            RegisterPrivacyDrain(PrivacyModule.Context, source.Drain);
        }
    }

    internal sealed class ContextSource
    {
        readonly ContextBridge bridge;

        internal ContextSource(ContextBridge bridge) { this.bridge = bridge; }

        internal static bool Supports(PrivacyTarget target)
        {
            return target != null && (target.Kind == PrivacyTargetKind.Session || target.Kind == PrivacyTargetKind.Group ||
                target.Kind == PrivacyTargetKind.Drill);
        }

        internal SessionStore Store(PrivacyTarget target)
        {
            target.Validate();
            if (!Supports(target)) throw new InvalidOperationException();
            return bridge.Storage(new SessionOwner(target.PluginId, target.Account, target.Contact, target.Group, target.Synthetic));
        }

        static PrivacyTarget FromRecord(SessionOwner owner)
        {
            if (owner.Drill) return PrivacyTarget.ForDrill(owner.Plugin, owner.Account, owner.Contact, owner.Group);
            return owner.Group ? PrivacyTarget.ForGroup(owner.Plugin, owner.Account, owner.Contact) :
                PrivacyTarget.ForSession(owner.Plugin, owner.Account, owner.Contact);
        }

        internal bool Drain(PrivacyTarget target)
        {
            target.Validate();
            return bridge.Drain(owner => target.Covers(FromRecord(owner)));
        }

        internal static CleanupInventory Snapshot(PrivacyTarget target, SessionBindings data)
        {
            var owner = FromRecord(data.Owner);
            if (!target.SameAs(owner)) throw new InvalidOperationException();
            var artifacts = new List<OwnedArtifact>();
            if (data.Library != null) artifacts.Add(new OwnedArtifact(owner, ArtifactKind.Binding, Guid.ParseExact(data.Library.Revision, "N")));
            if (data.Strategy != null) artifacts.Add(new OwnedArtifact(owner, ArtifactKind.Binding, Guid.ParseExact(data.Strategy.Revision, "N")));
            if (artifacts.Select(item => item.Id).Distinct().Count() != artifacts.Count) throw new InvalidOperationException();
            return new CleanupInventory(target, PrivacyModule.Context, data.Revision, artifacts, new CloudRecord[0]);
        }
    }

    internal sealed class ContextInventory : IPrivacyInventory
    {
        readonly ContextSource source;
        internal ContextInventory(ContextSource source) { this.source = source; }
        public PrivacyModule Module { get { return PrivacyModule.Context; } }

        public CleanupInventory Read(PrivacyTarget target)
        {
            if (!ContextSource.Supports(target)) return null;
            try { return source.Store(target).Inspect(data => ContextSource.Snapshot(target, data), false); }
            catch (Exception) { return null; }
        }
    }

    internal sealed class ContextCleaner : IPrivacyCleaner
    {
        readonly ContextSource source;
        internal ContextCleaner(ContextSource source) { this.source = source; }
        public PrivacyModule Module { get { return PrivacyModule.Context; } }
        public bool Supports(PrivacyTarget target) { return ContextSource.Supports(target); }

        public void Clean(CleanupExecutionContext context)
        {
            context.Stop.ThrowIfCancellationRequested();
            if (context.TicketId == Guid.Empty || !Supports(context.Target)) throw new InvalidOperationException();
            source.Store(context.Target).Inspect(data => {
                var current = ContextSource.Snapshot(context.Target, data);
                if (current.Revision != context.Revision || current.Artifacts.Count != context.Artifacts.Count ||
                    current.Artifacts.Any(item => context.Artifacts.Count(expected => expected != null &&
                        item.Owner.SameAs(expected.Owner) && item.Id == expected.Id && item.Kind == expected.Kind) != 1))
                    throw new InvalidOperationException("会话绑定已经变化，须重新盘点。");
                context.Stop.ThrowIfCancellationRequested();
                if (current.Artifacts.Count == 0) return false;
                data.Library = null; data.Strategy = null;
                data.Revoked = true; data.Revision = Guid.NewGuid();
                return true;
            }, true);
        }
    }
}
#endif
