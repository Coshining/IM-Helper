using System;
using System.Threading;
using IMHelper.App;
using IMHelper.Privacy;
using IMHelper.WeixinDevice;

internal static partial class Checks
{
    private static void Privacy()
    {
        using (var stop = new CancellationTokenSource())
        {
            var device = new Replay();
            var driver = new WriteDriver(scope => device);
            var modules = new DesktopModules { WriteDriver = driver };
            var registry = new PrivacyRegistry();
            modules.BindPrivacy(registry);
            foreach (PrivacyModule module in Enum.GetValues(typeof(PrivacyModule)))
                if (module != PrivacyModule.Weixin) modules.RegisterPrivacyDrain(module, ignored => true);
            var pair = registry.Find(PrivacyModule.Weixin);
            var account = PrivacyTarget.ForAccount("weixin", "acct");
            var group = PrivacyTarget.ForGroup("weixin", "acct", "group");
            var scopeId = new DesktopScope("acct", "group", true, false, stop.Token);
            using (var observer = driver.Bind(scopeId))
            {
                var binding = observer.Current;
                Check(pair.Inventory.Read(account) == null && !pair.Cleaner.Supports(group), "active grant");
                foreach (var other in new[] { PrivacyTarget.ForGroup("other", "acct", "group"),
                    PrivacyTarget.ForDrill("weixin", "acct", "group", true), PrivacyTarget.ForAccount("weixin", "else"),
                    PrivacyTarget.ForSession("weixin", "acct", "group"), PrivacyTarget.ForGroup("weixin", "acct", "else") })
                    Check(modules.DrainPrivacy(other) && !binding.Identity.Revoked.IsCancellationRequested, "isolation");
                Check(modules.DrainPrivacy(group) && binding.Identity.Revoked.IsCancellationRequested &&
                    observer.Current == null && device.Clicks == 0, "revoked");
            }
            using (var repeated = driver.Bind(scopeId)) Check(repeated.Current == null, "no rebind");
            Check(modules.DrainPrivacy(account), "drain");
            var empty = pair.Inventory.Read(account);
            Check(empty != null && empty.Artifacts.Count == 0 && empty.Cloud.Count == 0 &&
                empty.Revision == pair.Inventory.Read(account).Revision, "snapshot");
            pair.Cleaner.Clean(new CleanupExecutionContext(empty, Guid.NewGuid(), DateTimeOffset.UtcNow, stop.Token));
            var forged = new CleanupInventory(account, PrivacyModule.Weixin, empty.Revision,
                new[] { new OwnedArtifact(account, ArtifactKind.AuthorizationCache, Guid.NewGuid()) }, new CloudRecord[0]);
            bool rejected = false;
            try { pair.Cleaner.Clean(new CleanupExecutionContext(forged, Guid.NewGuid(), DateTimeOffset.UtcNow, stop.Token)); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && pair.Inventory.Read(account).Artifacts.Count == 0, "unowned");
        }
        Console.WriteLine("synthetic privacy scope, revocation, no rebind and inventory pass");
    }
}
