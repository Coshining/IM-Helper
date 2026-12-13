#if SDK_PRIVACY
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.Extensions;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        private readonly PluginGrants pluginGrants;
        internal DesktopModules(PluginGrants grants) { pluginGrants = grants; }
    }

    internal static class PluginPrivacyCheck
    {
        private static void Expect(bool condition, string field)
        {
            if (!condition) throw new InvalidOperationException(field);
        }

        private static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            catch (OperationCanceledException) { return; }
            throw new Exception("未拒绝无效请求");
        }

        private static CleanupExecutionContext Context(CleanupInventory inventory)
        {
            return new CleanupExecutionContext(inventory, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);
        }

        private static void Run(string folder)
        {
            var grants = new PluginGrants(folder);
            var modules = new DesktopModules(grants);
            var registry = new PrivacyRegistry();
            modules.BindPrivacy(registry);
            foreach (PrivacyModule module in Enum.GetValues(typeof(PrivacyModule)))
                if (module != PrivacyModule.Plugins) modules.RegisterPrivacyDrain(module, target => true);
            var pair = registry.Find(PrivacyModule.Plugins);
            Expect(pair != null && !Directory.Exists(folder), "register");
            var account = PrivacyTarget.ForAccount("one", "A");
            var plugin = PrivacyTarget.ForPlugin("one");
            var session = PrivacyTarget.ForSession("one", "A", "chat");
            var others = new[] { PrivacyTarget.ForAccount("one", "B"), PrivacyTarget.ForAccount("two", "A"), PrivacyTarget.ForPlugin("two") };
            Expect(!pair.Cleaner.Supports(session) && pair.Inventory.Read(session) == null, "session");
            var empty = pair.Inventory.Read(account);
            Expect(empty.Revision != Guid.Empty && empty.Artifacts.Count == 0, "empty");
            grants.Remember(PluginInventory.Scope(plugin), new string('a', 64));
            var pluginFile = Directory.GetFiles(folder).Single();
            foreach (var target in others.Concat(new[] { account }))
                grants.Remember(PluginInventory.Scope(target), new string('a', 64));
            var before = pair.Inventory.Read(account);
            var fresh = new PluginInventory(new PluginGrants(folder));
            Expect(before.Artifacts.Single().Owner.SameAs(account) && fresh.Read(account).Revision == before.Revision, "persisted");
            Reject(() => pair.Cleaner.Clean(Context(empty)));
            grants.Remember(PluginInventory.Scope(account), new string('b', 64));
            Reject(() => pair.Cleaner.Clean(Context(before)));
            var current = pair.Inventory.Read(account);
            var forged = new CleanupInventory(account, PrivacyModule.Plugins, current.Revision,
                new[] { new OwnedArtifact(others[1], ArtifactKind.AuthorizationCache, current.Artifacts[0].Id) }, new CloudRecord[0]);
            Reject(() => pair.Cleaner.Clean(Context(forged)));
            byte[] original = File.ReadAllBytes(pluginFile);
            File.WriteAllBytes(pluginFile, new byte[] { 1, 2 });
            Expect(pair.Inventory.Read(plugin) == null, "corrupt");
            File.WriteAllBytes(pluginFile, original);
            var flags = new int[7];
            var bindings = new[] { session, session, PrivacyTarget.ForGroup("one", "A", "chat"), PrivacyTarget.ForDrill("one", "A", "chat"),
                PrivacyTarget.ForSession("two", "A", "chat"), PrivacyTarget.ForSession("one", "B", "chat"), PrivacyTarget.ForSession("one", "A", "next") };
            for (int index = 0; index < bindings.Length; index++)
            {
                int slot = index;
                grants.Bind(PluginInventory.Scope(bindings[index]), () => flags[slot]++);
            }
            var revoked = grants.Bind(PluginInventory.Scope(session), () => { });
            Expect(modules.DrainPrivacy(session) && flags.SequenceEqual(new[] { 1, 1, 0, 0, 0, 0, 0 }), "session.revoke");
            Reject(() => revoked.Commit(() => { }));
            Reject(() => grants.Bind(PluginInventory.Scope(session), () => { }));
            Expect(modules.DrainPrivacy(account) && flags.SequenceEqual(new[] { 1, 1, 1, 0, 0, 0, 1 }), "account.revoke");
            pair.Cleaner.Clean(Context(current)); pair.Cleaner.Clean(Context(current));
            Expect(fresh.Read(account).Artifacts.Count == 0 && fresh.Read(plugin).Artifacts.Count == 1, "account.clear");
            Expect(modules.DrainPrivacy(plugin) && flags.SequenceEqual(new[] { 1, 1, 1, 0, 0, 1, 1 }), "plugin.revoke");
            pair.Cleaner.Clean(Context(pair.Inventory.Read(plugin)));
            Expect(fresh.Read(plugin).Artifacts.Count == 0 && others.All(target => fresh.Read(target).Artifacts.Count == 1), "plugin.clear");
            int attempts = 0;
            grants.Bind(PluginInventory.Scope(bindings[3]), () => { if (++attempts == 1) throw new IOException(); });
            Expect(!modules.DrainPrivacy(bindings[3]) && modules.DrainPrivacy(bindings[3]) && attempts == 2, "retry");
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                var lease = grants.Bind(PluginInventory.Scope(bindings[4]), () => { });
                var writer = Task.Run(() => lease.Commit(() => { entered.Set(); release.Wait(3000); }));
                Expect(entered.Wait(2000), "writer.start");
                var drain = Task.Run(() => modules.DrainPrivacy(bindings[4]));
                Expect(!drain.Wait(100), "writer.drain");
                release.Set();
                Expect(writer.Wait(2000) && drain.Wait(2000) && drain.Result, "writer.finish");
                Reject(() => lease.Commit(() => { }));
            }
        }

        private static void Main()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "privacy-" + Guid.NewGuid().ToString("N"));
            Run(folder);
            foreach (var file in Directory.GetFiles(folder, "*.grant")) File.Delete(file);
            Directory.Delete(folder);
            Console.WriteLine("T18 合成插件：独立盘点、版本、损坏、跨插件归属、精确撤销、账号和插件缓存幂等清理通过");
        }
    }
}
#endif
