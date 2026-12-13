using System;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.Extensions;
using IMHelper.Extensions.V1;

internal static partial class Check
{
    private static void Runtime()
    {
        var root = AppDomain.CurrentDomain.BaseDirectory;
        var folder = Directory.CreateDirectory(Path.Combine(root, "probe-" + Guid.NewGuid().ToString("N"))).FullName;
        var manifest = Path.Combine(folder, Package.Manifest);
        string config = File.ReadAllText("sdk/template/manifest.toml").Replace("rules.toml", "Probe.exe");
        File.WriteAllText(manifest, config);
        File.Copy(Path.Combine(root, "Probe.exe"), Path.Combine(folder, "Probe.exe"));
        File.WriteAllText(Path.Combine(folder, "compatibility.txt"), "仅合成进程");
        File.WriteAllText(Path.Combine(folder, "samples.toml"), "layout = \"A\"");
        var old = new Package(folder, true);
        var read = new[] { "read" };
        var token = CancellationToken.None;
        using (var healthy = ObservationFactory.Start(old, old.Digest, read, token))
        {
            using (var stop = new CancellationTokenSource())
            using (var interrupted = ObservationFactory.Start(old, old.Digest, read, stop.Token))
            {
                var sample = interrupted.Read(token).Single();
                Require(sample.Chat.title == "虚拟联系人" && Preview.Suggest(sample.Chat) != "", "03 rpc.chat.snapshot");
                stop.Cancel();
                Reject(() => interrupted.Read(token), "rpc.disconnected");
            }
            using (var restarted = ObservationFactory.Start(old, old.Digest, read, token))
                Require(restarted.Read(token).Single().Chat.phase == "initial", "04 recovery.baseline");
            Require(healthy.Read(token).Single().Window.visible, "05 isolation");
        }
        Console.WriteLine("03–05 双进程握手与合成观察、终止、重启、独立存活通过");
        File.WriteAllText(manifest, config.Replace("\"read\"", "\"read,write,network,capture\"").Replace("\"observe\"", "\"observe,send\""));
        Reject(() => new Package(folder), "toml.sha256");
        var upgrade = new Package(folder, true);
        Reject(() => ObservationFactory.Start(upgrade, old.Digest, read, token), "approval.digest");
        Reject(() => ObservationFactory.Start(upgrade, upgrade.Digest, read, token), "approval.digest");
        Reject(() => ObservationFactory.Start(upgrade, upgrade.Digest, upgrade.Permissions, token), "policy.readOnly");
        File.WriteAllText(manifest, config.Replace("protocol = \"1\"", "protocol = \"2\""));
        Reject(() => new Package(folder), "toml.protocol");
        File.WriteAllText(manifest, config.Replace("Probe.exe", "../Probe.exe"));
        Reject(() => new Package(folder), "toml.entry");
        var order = new EventOrder();
        order.Accept(new Stamp { instance = "old", sequence = 2 });
        Require(!order.Dirty, "06 stamp.instance");
        order.Accept(new Stamp { instance = order.Instance, sequence = 1 });
        Require(order.Dirty && !order.Recovery, "06 stamp.sequence");
        order.Dirty = false;
        order.Accept(new Stamp { instance = order.Instance, sequence = 1 });
        Require(!order.Dirty, "06 stamp.duplicate");
        order.Accept(new Stamp { instance = order.Instance, sequence = 3 });
        Require(order.Recovery, "06 stamp.gap");
        Console.WriteLine("06 拒绝不兼容版本、摘要变更、越界路径和权限升级；事件去重、跳序恢复通过");
        var index = folder + "-index";
        var catalog = new Catalog(index, "A");
        var template = new Package("sdk/template");
        catalog.Install(template);
        File.WriteAllText(manifest, config);
        var next = new Package(folder, true);
        catalog.Install(next);
        catalog = new Catalog(index, "A");
        Require(catalog.Load(next.Id, false).Digest == next.Digest && catalog.Load(next.Id, true).Digest == template.Digest, "07 rollback");
        Require(!new Catalog(index, "B").Ids.Any(), "07 account");
        catalog.Install(template);
        Require(catalog.Load(next.Id, false).Digest == template.Digest, "07 restore");
        catalog.Remove(next.Id);
        Require(!new Catalog(index, "A").Ids.Any() && File.Exists(manifest), "07 uninstall");
        File.Delete(Path.Combine(index, Package.Hash(Codec.Utf8.GetBytes("A")) + ".dat"));
        Directory.Delete(index);
        Console.WriteLine("07 本机加密登记、隔离、回退、卸载保留源包通过");
        foreach (var name in new[] { "Probe.exe", Package.Manifest, "compatibility.txt", "samples.toml" })
            File.Delete(Path.Combine(folder, name));
        Directory.Delete(folder);
    }
}
