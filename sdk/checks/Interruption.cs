using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.Extensions;
using IMHelper.Extensions.V1;

internal static partial class Check
{
    private sealed class SandboxReplay : IDisposable
    {
        private readonly Process child;
        private readonly Timer timer;
        private readonly StreamWriter input;
        private readonly StreamReader output;
        private int sequence;

        internal SandboxReplay()
        {
            child = Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Probe.exe"), "--synthetic") {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true });
            timer = new Timer(state => Terminate(), null, 10000, Timeout.Infinite);
            input = new StreamWriter(child.StandardInput.BaseStream, Codec.Utf8) { AutoFlush = true };
            output = new StreamReader(child.StandardOutput.BaseStream, Codec.Utf8, false);
        }

        internal object Call(string method, object request)
        {
            input.WriteLine(Rpc.Frame(++sequence, method, request));
            var reply = Rpc.Parse(Rpc.Read(output), method);
            Require(reply.Id == sequence, "08 rpc.id");
            return reply.Payload;
        }

        internal void Initialize(params string[] grants)
        {
            var ready = (Ready)Call("initialize", new Hello { protocol = 1, instance = Guid.NewGuid().ToString("N"), grants = grants });
            Require(ready.capabilities.SequenceEqual(grants), "08 initialize.grants");
        }

        private void Terminate()
        {
            try { if (!child.HasExited) child.Kill(); } catch (InvalidOperationException) { }
        }

        public void Dispose()
        {
            timer.Dispose(); Terminate(); Require(child.WaitForExit(3000), "08 terminate"); child.Dispose();
        }
    }

    private static void Replay()
    {
        var target = new TargetCheck { account = "test", conversation = "peer", operation = "synthetic-one", tail = "a",
            binding = new Binding { window = "demo", generation = 1 } };
        var command = new Commit { body = "合成测试", target = target, digest = Package.Hash(Codec.Utf8.GetBytes("合成测试")) };
        using (var initial = new SandboxReplay())
        {
            initial.Initialize("observe", "send");
            command.permit = (Permit)initial.Call("send.prepare", target);
            command.expires = command.permit.expires;
        }
        using (var resumed = new SandboxReplay())
        {
            resumed.Initialize("observe");
            Require(((Fault)resumed.Call("send.commit", command)).code == -32006, "08 denied");
            resumed.Initialize("observe", "send", "feed");
            Require(((Fault)resumed.Call("send.commit", command)).code == -32006, "08 expired");
            target.operation = "synthetic-two";
            command.permit = (Permit)resumed.Call("send.prepare", target);
            command.expires = command.permit.expires;
            var cancel = new Cancel { operation = target.operation };
            Require(((Outcome)resumed.Call("send.cancel", cancel)).status == "notExecuted", "08 cancel");
            Require(((Outcome)resumed.Call("send.commit", command)).status == "notExecuted", "08 cancelled");
            target.operation = "synthetic-three";
            command.permit = (Permit)resumed.Call("send.prepare", target);
            command.expires = command.permit.expires;
            Require(((Outcome)resumed.Call("send.commit", command)).status == "pendingEcho", "08 pending");
            Require(((Outcome)resumed.Call("send.commit", command)).status == "pendingEcho", "08 duplicate");
            var query = new FeedQuery { account = "test", anchor = "", pages = 1, milliseconds = 100 };
            var first = (Feed)resumed.Call("feed.scan", query);
            query.anchor = first.items.Single().anchor;
            var second = (Feed)resumed.Call("feed.scan", query);
            Require(!first.complete && second.complete && second.overlap == query.anchor && second.items.Single().anchor != query.anchor, "09 feed.overlap");
            resumed.Call("shutdown", new Empty());
        }
        Console.WriteLine("08–09 合成预检后杀进程、重连只读、旧操作失效、取消与幂等、动态翻页通过");
    }
}
