using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using IMHelper.Extensions;
using IMHelper.Extensions.V1;

internal static class T14Isolation
{
    private static string root;
    private static string failingStage;

    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidDataException(label);
    }

    private static void Stage(string name)
    {
        failingStage = name;
    }

    private static void Passed(string name)
    {
        Console.WriteLine("通过 " + name);
    }

    private static string PackageFolder(string name, string mode, bool send)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        bool program = send || mode == "incompatible" || mode == "out-of-order";
        string entry = program ? "Plugin.exe" : "rules.toml";
        var manifest = "id = \"org.example." + name + "\"\nversion = \"1.0\"\nprotocol = \"1\"\nhost_min = \"1.0\"\n" +
            "target = \"SyntheticIM\"\ntarget_min = \"1.0\"\ntarget_max = \"1.9\"\nentry = \"" + entry + "\"\n" +
            "capabilities = \"" + (send ? "observe,send" : "observe") + "\"\npermissions = \"" +
            (send ? "read,write" : "read") + "\"\nsha256 = \"" + new string('0', 64) + "\"\n";
        File.WriteAllText(Path.Combine(folder, "manifest.toml"), manifest, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, "samples.toml"), "layout = \"A\"\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, "compatibility.txt"), "仅合成离线验收。\n", new UTF8Encoding(false));
        if (program) File.Copy(Path.Combine(root, "SyntheticPlugin.exe"), Path.Combine(folder, "Plugin.exe"));
        else File.WriteAllText(Path.Combine(folder, "rules.toml"), "window = \"模拟窗口\"\naccount = \"user.\"\nconversation = \"chat.\"\nself = \"out.\"\nother = \"in.\"\nsystem = \"sys.\"\nunknown = \"misc.\"\ninput = \"editor\"\nbutton = \"submit\"\n", new UTF8Encoding(false));
        return folder;
    }

    private static void Compatibility()
    {
        Stage("不兼容协议拒绝");
        var folder = PackageFolder("bad-protocol", "incompatible", false);
        new Package(folder, true);
        try
        {
            using (ObservationFactory.Start(new Package(folder), new Package(folder).Digest, new[] { "read" }, CancellationToken.None)) { }
        }
        catch (InvalidDataException error)
        {
            Require(error.Message.Contains("result.protocol"), "协议拒绝位置：" + error.Message);
            Passed("不兼容协议在 result.protocol 被拒绝");
            return;
        }
        throw new InvalidDataException("不兼容协议未被拒绝");
    }

    private static void PermissionUpgrade()
    {
        Stage("权限升级拒绝");
        var folder = PackageFolder("permission-upgrade", "healthy", true);
        var text = File.ReadAllText(Path.Combine(folder, "manifest.toml"), Encoding.UTF8)
            .Replace("capabilities = \"observe\"", "capabilities = \"observe,send\"")
            .Replace("permissions = \"read\"", "permissions = \"read,write\"");
        File.WriteAllText(Path.Combine(folder, "manifest.toml"), text, new UTF8Encoding(false));
        var changed = new Package(folder, true);
        try
        {
            using (ObservationFactory.Start(changed, changed.Digest, changed.Permissions, CancellationToken.None)) { }
        }
        catch (InvalidDataException error)
        {
            Require(error.Message == "policy.readOnly", "权限拒绝位置：" + error.Message);
            Passed("新增 write 权限在 policy.readOnly 被拒绝");
            return;
        }
        throw new InvalidDataException("权限升级未被拒绝");
    }

    private static void OutOfOrder()
    {
        Stage("乱序通知恢复");
        var folder = PackageFolder("out-of-order", "out-of-order", false);
        var package = new Package(folder, true);
        using (var source = ObservationFactory.Start(package, package.Digest, new[] { "read" }, CancellationToken.None))
        {
            var result = source.Read(CancellationToken.None).Single();
            Require(result.Chat.phase == "recovery", "乱序事件后未标记 recovery");
            Require(result.Chat.account == "synthetic" && result.Chat.messages.Single().text == "合成样本", "恢复后的合成快照无效");
        }
        Passed("乱序事件触发恢复并返回新基线");
    }

    private sealed class Child : IDisposable
    {
        internal readonly Process Process;
        internal readonly StreamWriter Input;
        internal readonly StreamReader Output;
        private int requestId;

        internal Child(string executable, string arguments)
        {
            Process = Process.Start(new ProcessStartInfo(executable, arguments) { CreateNoWindow = true,
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = root });
            Process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            Input = new StreamWriter(Process.StandardInput.BaseStream, Codec.Utf8) { AutoFlush = true, NewLine = "\n" };
            Output = new StreamReader(Process.StandardOutput.BaseStream, Codec.Utf8, false);
        }

        internal object Call(string method, object payload)
        {
            int id = ++requestId;
            Input.WriteLine(Rpc.Frame(id, method, payload));
            for (;;)
            {
                var response = Rpc.Parse(Rpc.Read(Output), method);
                if (response.Id == 0) continue;
                Require(response.Id == id, "RPC id 不匹配");
                return response.Payload;
            }
        }

        public void Dispose()
        {
            try { if (!Process.HasExited) Process.Kill(); } catch (InvalidOperationException) { }
            Process.WaitForExit(3000);
            Process.Dispose();
        }
    }

    private static Hello Hello(string instance, params string[] grants)
    {
        return new Hello { protocol = 1, instance = instance, grants = grants };
    }

    private static TargetCheck Target(string operation)
    {
        return new TargetCheck { account = "test", conversation = "peer", operation = operation, tail = "a",
            binding = new Binding { window = "demo", generation = 1 } };
    }

    private static void StopRestartIsolation()
    {
        Stage("停止重启后旧操作失效及插件隔离");
        var executable = Path.Combine(root, "Simulation.exe");
        using (var second = new Child(executable, "--synthetic"))
        {
            var secondInstance = Guid.NewGuid().ToString("N");
            var ready = (Ready)second.Call("initialize", Hello(secondInstance, "observe"));
            Require(ready.capabilities.SequenceEqual(new[] { "observe" }), "第二插件握手失败");
            var listed = (WindowList)second.Call("windows.list", new Empty());
            Require(listed.items.Length == 1, "第二插件未返回合成窗口");
            var pid = second.Process.Id;

            Permit permit;
            var target = Target("before-restart");
            using (var first = new Child(executable, "--synthetic"))
            {
                var firstReady = (Ready)first.Call("initialize", Hello(Guid.NewGuid().ToString("N"), "observe", "send"));
                Require(firstReady.capabilities.Contains("send"), "初始合成授权未授予 send");
                permit = (Permit)first.Call("send.prepare", target);
            }

            using (var restarted = new Child(executable, "--synthetic"))
            {
                var restartedReady = (Ready)restarted.Call("initialize", Hello(Guid.NewGuid().ToString("N"), "observe", "send"));
                Require(restartedReady.capabilities.Contains("send"), "重启握手未授予测试能力");
                var body = "仅用于测试的合成旧操作";
                var commit = new Commit { target = target, permit = permit, body = body,
                    digest = Package.Hash(Codec.Utf8.GetBytes(body)), expires = permit.expires };
                var denied = restarted.Call("send.commit", commit) as Fault;
                Require(denied != null && denied.code == -32006, "重启后旧操作未被拒绝");
            }

            Require(!second.Process.HasExited && second.Process.Id == pid, "另一插件进程未独立存活");
            var after = (WindowList)second.Call("windows.list", new Empty());
            Require(after.items.Length == 1, "另一插件重启后不再响应");
        }
        Passed("新进程拒绝旧 send 操作，另一插件进程保持响应");
    }

    private static int Main(string[] args)
    {
        try
        {
            root = args[0];
            Compatibility();
            PermissionUpgrade();
            OutOfOrder();
            StopRestartIsolation();
            Console.WriteLine("T14 隔离验收通过：4/4");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("失败位置：" + failingStage + "；原因：" + error.Message);
            return 1;
        }
    }
}
