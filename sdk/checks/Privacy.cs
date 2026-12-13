#if SDK_PRIVACY
using System;
using System.IO;
using System.Linq;
using System.Threading;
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
            var pair = registry.Find(PrivacyModule.Plugins);
            Expect(pair != null && !Directory.Exists(folder), "register");
            var account = PrivacyTarget.ForAccount("one", "A");
            var plugin = PrivacyTarget.ForPlugin("one");
            var session = PrivacyTarget.ForSession("one", "A", "chat");
            var others = new[] { PrivacyTarget.ForAccount("one", "B"), PrivacyTarget.ForAccount("two", "A"), PrivacyTarget.ForPlugin("two") };
            Expect(!pair.Cleaner.Supports(session) && pair.Inventory.Read(session) == null, "session");
            var empty = pair.Inventory.Read(account);
            Expect(empty.Revision != Guid.Empty && empty.Artifacts.Count == 0, "empty");
            foreach (var target in others.Concat(new[] { account, plugin }))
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
            var pluginFile = Directory.GetFiles(folder).Single(path => {
                var testFolder = folder + "-check";
                Directory.CreateDirectory(testFolder);
                string copy = Path.Combine(testFolder, Path.GetFileName(path));
                File.Copy(path, copy);
                bool found = new PluginGrants(testFolder).Read(PluginInventory.Scope(plugin)) != null;
                File.Delete(copy); Directory.Delete(testFolder); return found;
            });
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
            Expect(modules.RevokePluginsPrivacy(session) && flags.SequenceEqual(new[] { 1, 1, 0, 0, 0, 0, 0 }), "session.revoke");
            Reject(() => grants.Bind(PluginInventory.Scope(session), () => { }));
            Expect(modules.RevokePluginsPrivacy(account) && flags.SequenceEqual(new[] { 1, 1, 1, 0, 0, 0, 1 }), "account.revoke");
            pair.Cleaner.Clean(Context(current)); pair.Cleaner.Clean(Context(current));
            Expect(fresh.Read(account).Artifacts.Count == 0 && fresh.Read(plugin).Artifacts.Count == 1, "account.clear");
            Expect(modules.RevokePluginsPrivacy(plugin) && flags.SequenceEqual(new[] { 1, 1, 1, 0, 0, 1, 1 }), "plugin.revoke");
            pair.Cleaner.Clean(Context(pair.Inventory.Read(plugin)));
            Expect(fresh.Read(plugin).Artifacts.Count == 0 && others.All(target => fresh.Read(target).Artifacts.Count == 1), "plugin.clear");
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
