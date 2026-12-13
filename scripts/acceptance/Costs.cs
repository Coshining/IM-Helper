using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.Replies;

internal static partial class Probe
{
    private sealed class Transport
    {
        internal int Calls;
        internal bool Hang;

        public Task<byte[]> Offline(HttpWebRequest request, byte[] payload, CancellationToken stop)
        {
            Interlocked.Increment(ref Calls);
            if (!Hang) throw new WebException("synthetic", WebExceptionStatus.ConnectFailure);
            return new TaskCompletionSource<byte[]>().Task;
        }
    }

    private static ReplyStatus Request(CloudReplyService service, ReplyPreview plan, ReplyData approved)
    {
        return service.GenerateAsync(plan, approved, () => true, CancellationToken.None).GetAwaiter().GetResult().Status;
    }

    private static void Costs()
    {
        const string marker = "qa-only-secret";
        const string message = "虚构预算样本";
        var root = Path.Combine(Environment.CurrentDirectory, ".codex", "meter");
        var store = new ReplyStore(root, "qa-local");
        var context = new ReplyContext { Messages = new[] { new ReplyMessage(true, message) } };
        var settings = new ReplySettings { Endpoint = "https://qa.invalid", Region = "离线", Model = "demo",
            Provider = "虚构", Retention = "不外发", DailyLimitYuan = 0, InputYuanPerMillion = 1,
            OutputYuanPerMillion = 1, TimeoutMilliseconds = 1000 };
        var transport = new Transport();
        var post = Delegate.CreateDelegate(ProductType("IMHelper.Replies.ReplyPost"), transport, "Offline");
        var service = (CloudReplyService)New("IMHelper.Replies.CloudReplyService", store, post);
        if (!Object.ReferenceEquals(Get(service, "post"), post)) throw new InvalidOperationException();
        store.Configure(settings, marker);
        var plan = service.Preview(context);
        Check("T19.zeroBudget", plan.Status == ReplyStatus.BudgetExceeded &&
            Request(service, plan, plan.Data) == ReplyStatus.BudgetExceeded && transport.Calls == 0);
        settings.DailyLimitYuan = 10;
        store.Configure(settings, marker);
        plan = service.Preview(context);
        Check("T18.deniedNoPost", plan.Status == ReplyStatus.Ready &&
            Request(service, plan, ReplyData.None) == ReplyStatus.Denied && transport.Calls == 0);
        settings.Provider = "虚构二";
        store.Configure(settings, marker);
        Check("T18.providerChanged", Request(service, plan, plan.Data) == ReplyStatus.Stale && transport.Calls == 0);
        plan = service.Preview(context);
        Check("T19.offline", Request(service, plan, plan.Data) == ReplyStatus.NetworkError && transport.Calls == 1);
        Check("T19.noRetry", Request(service, plan, plan.Data) == ReplyStatus.Stale && transport.Calls == 1);
        transport.Hang = true;
        plan = service.Preview(context);
        Check("T19.timeout", Request(service, plan, plan.Data) == ReplyStatus.Timeout && transport.Calls == 2);
        var restored = new CloudReplyService(new ReplyStore(root, "qa-local")).Preview(context);
        Check("T19.reservedAfterRestart", restored.Usage.DailyReservedYuan > 0 && transport.Calls == 2);
        string log = File.ReadAllText(Path.Combine(Environment.CurrentDirectory, "logs", "replies.log"));
        Check("T18.redactedFailures", log.Contains("Timeout") && log.Contains("NetworkError") &&
            !log.Contains(message) && !log.Contains(marker));
    }
}
