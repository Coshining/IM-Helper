using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using IMHelper.Extensions.V1;

internal sealed class Simulation
{
    private string[] grants;
    private readonly Dictionary<string, string> completed = new Dictionary<string, string>();
    private TargetCheck prepared;
    private Permit ticket;

    internal Ready Initialize(Hello hello)
    {
        ticket = null;
        grants = hello.grants.Intersect(new[] { "observe", "send", "feed" }).ToArray();
        return new Ready { protocol = 1, capabilities = grants, targetVersion = "1.0", reason = "" };
    }

    private static Fault Refuse() { return new Fault { code = -32006, message = "无本次授权" }; }

    internal object Handle(Rpc call)
    {
        if (call.Method == "feed.scan" && grants.Contains("feed"))
        {
            var scan = (FeedQuery)call.Payload;
            if (scan.account != "test") return Refuse();
            bool next = scan.anchor == "p2";
            return new Feed { items = new[] { new Post { author = "合成", anchor = next ? "p1" : "p2", text = "动态" } },
                overlap = next ? "p2" : "", complete = next, reason = next ? "" : "pageLimit" };
        }
        if (!grants.Contains("send")) return Refuse();
        if (call.Method == "send.prepare")
        {
            var target = (TargetCheck)call.Payload;
            if (completed.ContainsKey(target.operation) || target.account != "test" || target.conversation != "peer" ||
                target.binding.window != "demo" || target.binding.generation != 1 || target.tail != "a" || target.context != null) return Refuse();
            prepared = target;
            ticket = new Permit { ticket = Guid.NewGuid().ToString("N"), expires = DateTime.UtcNow.AddSeconds(5).ToString("o") };
            return ticket;
        }
        var commit = call.Payload as Commit;
        var cancel = call.Payload as Cancel;
        if (commit == null && cancel == null) return Refuse();
        string operation = cancel == null ? commit.target.operation : cancel.operation;
        string status;
        if (completed.TryGetValue(operation, out status)) return new Outcome { status = status };
        if (ticket == null || operation != prepared.operation) return Refuse();
        if (commit != null)
        {
            string digest;
            using (var hash = SHA256.Create()) digest = BitConverter.ToString(hash.ComputeHash(Codec.Utf8.GetBytes(commit.body))).Replace("-", "").ToLowerInvariant();
            if (Codec.Encode(commit.target) != Codec.Encode(prepared) || Codec.Encode(commit.permit) != Codec.Encode(ticket) ||
                DateTimeOffset.UtcNow > DateTimeOffset.Parse(commit.expires) || DateTimeOffset.Parse(commit.expires) > DateTimeOffset.Parse(ticket.expires) ||
                commit.digest != digest) return Refuse();
        }
        ticket = null;
        completed[operation] = cancel != null ? "notExecuted" : "pendingEcho";
        return new Outcome { status = completed[operation] };
    }
}
