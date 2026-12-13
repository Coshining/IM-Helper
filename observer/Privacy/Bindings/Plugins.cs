#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using IMHelper.Extensions;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void BindPluginsPrivacy(IPrivacyRegistration registry)
        {
            registry.Register(new PluginCleaner(pluginGrants), new PluginInventory(pluginGrants));
            RegisterPrivacyDrain(PrivacyModule.Plugins, RevokePluginsPrivacy);
        }

        internal bool RevokePluginsPrivacy(PrivacyTarget target)
        {
            return pluginGrants.Revoke(PluginInventory.Scope(target));
        }
    }

    internal sealed class PluginInventory : IPrivacyInventory
    {
        private readonly PluginGrants grants;
        internal PluginInventory(PluginGrants grants) { this.grants = grants; }
        public PrivacyModule Module { get { return PrivacyModule.Plugins; } }

        internal static GrantScope Scope(PrivacyTarget target)
        {
            target.Validate();
            return new GrantScope(target.PluginId, target.Account, target.Contact, target.Group, target.Synthetic);
        }

        internal static Guid EmptyRevision(PrivacyTarget target)
        {
            return Guid.ParseExact(target.ScopeKey().Substring(0, 32), "N");
        }

        public CleanupInventory Read(PrivacyTarget target)
        {
            var scope = Scope(target);
            if (scope.Contact != "") return null;
            GrantRecord record;
            try { record = grants.Read(scope); }
            catch (IOException) { return null; }
            catch (CryptographicException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (ArgumentException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            if (record == null) return new CleanupInventory(target, Module, EmptyRevision(target), new OwnedArtifact[0], new CloudRecord[0]);
            var owner = record.Owner.Account == "" ? PrivacyTarget.ForPlugin(record.Owner.Plugin) :
                PrivacyTarget.ForAccount(record.Owner.Plugin, record.Owner.Account);
            return new CleanupInventory(owner, Module, record.Revision,
                new[] { new OwnedArtifact(owner, ArtifactKind.AuthorizationCache, record.Id) }, new CloudRecord[0]);
        }
    }

    internal sealed class PluginCleaner : IPrivacyCleaner
    {
        private readonly PluginGrants grants;
        internal PluginCleaner(PluginGrants grants) { this.grants = grants; }
        public PrivacyModule Module { get { return PrivacyModule.Plugins; } }
        public bool Supports(PrivacyTarget target)
        {
            return target != null && (target.Kind == PrivacyTargetKind.Plugin || target.Kind == PrivacyTargetKind.Account);
        }

        public void Clean(CleanupExecutionContext context)
        {
            context.Stop.ThrowIfCancellationRequested();
            if (!Supports(context.Target) || context.Revision == Guid.Empty || context.Artifacts.Count > 1)
                throw new InvalidOperationException("授权范围不符");
            var scope = PluginInventory.Scope(context.Target);
            var item = context.Artifacts.SingleOrDefault();
            if (context.Artifacts.Count == 0)
            {
                if (context.Revision != PluginInventory.EmptyRevision(context.Target) || grants.Read(scope) != null)
                    throw new InvalidOperationException("授权缓存已变化");
                return;
            }
            if (item == null || !context.Target.SameAs(item.Owner) || item.Kind != ArtifactKind.AuthorizationCache || item.Id == Guid.Empty)
                throw new InvalidOperationException("非独占授权缓存");
            grants.Clear(scope, context.Revision, item.Id, context.Stop);
        }
    }
}
#endif
