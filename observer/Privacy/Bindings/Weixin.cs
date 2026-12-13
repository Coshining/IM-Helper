#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Linq;
using IMHelper.Privacy;
using IMHelper.WeixinDevice;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void BindWeixinPrivacy(IPrivacyRegistration registry)
        {
            var driver = WriteDriver as IMHelper.WeixinDevice.WriteDriver;
            if (driver == null) return;
            var cache = new WeixinAccess(driver);
            registry.Register(new WeixinCleaner(cache), new WeixinInventory(cache));
            RegisterPrivacyDrain(PrivacyModule.Weixin, cache.Revoke);
        }
    }

    internal sealed class WeixinAccess
    {
        private readonly IMHelper.WeixinDevice.WriteDriver driver;
        private readonly Dictionary<string, PrivacyTarget> blocked = new Dictionary<string, PrivacyTarget>();

        internal WeixinAccess(IMHelper.WeixinDevice.WriteDriver driver)
        {
            this.driver = driver;
            driver.Permitted = (account, contact, group) => {
                var exact = Session(account, contact, group);
                lock (blocked) return !blocked.Values.Any(item => item.Covers(exact));
            };
        }

        private static PrivacyTarget Session(string account, string contact, bool group)
        {
            return group ? PrivacyTarget.ForGroup(VerifiedChat.Plugin, account, contact) :
                PrivacyTarget.ForSession(VerifiedChat.Plugin, account, contact);
        }

        internal bool Revoke(PrivacyTarget target)
        {
            target.Validate();
            if (target.PluginId != VerifiedChat.Plugin || target.Synthetic) return true;
            lock (blocked) blocked[target.ScopeKey()] = target;
            return driver.Drain(identity => identity.Plugin == VerifiedChat.Plugin &&
                target.Covers(Session(identity.Account, identity.Contact, identity.Group)));
        }

        internal bool Drained(PrivacyTarget target)
        {
            return driver.EmptyFor(identity => identity.Plugin == VerifiedChat.Plugin &&
                target.Covers(Session(identity.Account, identity.Contact, identity.Group)));
        }
    }

    internal sealed class WeixinInventory : IPrivacyInventory
    {
        private readonly WeixinAccess access;
        internal WeixinInventory(WeixinAccess access) { this.access = access; }
        public PrivacyModule Module { get { return PrivacyModule.Weixin; } }

        internal static bool Supports(PrivacyTarget target)
        {
            return target != null && target.PluginId == VerifiedChat.Plugin &&
                (target.Kind == PrivacyTargetKind.Plugin || target.Kind == PrivacyTargetKind.Account);
        }

        internal static Guid EmptyVersion(PrivacyTarget target)
        {
            return Guid.ParseExact(target.ScopeKey().Substring(0, 32), "N");
        }

        public CleanupInventory Read(PrivacyTarget target)
        {
            if (!Supports(target) || !access.Drained(target)) return null;
            return new CleanupInventory(target, Module, EmptyVersion(target), new OwnedArtifact[0], new CloudRecord[0]);
        }
    }

    internal sealed class WeixinCleaner : IPrivacyCleaner
    {
        private readonly WeixinAccess access;
        internal WeixinCleaner(WeixinAccess access) { this.access = access; }
        public PrivacyModule Module { get { return PrivacyModule.Weixin; } }
        public bool Supports(PrivacyTarget target) { return WeixinInventory.Supports(target); }

        public void Clean(CleanupExecutionContext context)
        {
            context.Stop.ThrowIfCancellationRequested();
            if (!Supports(context.Target) || context.TicketId == Guid.Empty || context.Artifacts.Count != 0 ||
                !access.Drained(context.Target) || context.Revision != WeixinInventory.EmptyVersion(context.Target))
                throw new InvalidOperationException("设备不持久化授权缓存，拒绝未核实的清理项。");
        }
    }
}
#endif
