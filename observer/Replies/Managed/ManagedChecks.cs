#if IMHELPER_APP
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Replies.Checks
{
    internal sealed class ManagedChecks
    {
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private DesktopScope scope;
        private int tests, requests, prompts, reads;
        private bool allowed;
        private string version = "v1", payload;
        private Action respond;
        private TaskCompletionSource<byte[]> delayed;
        private readonly int ui = Thread.CurrentThread.ManagedThreadId;

        public static int Run(string directory)
        {
            var suite = new ManagedChecks();
            using (suite.stop)
            using (var owner = new Form())
            {
                suite.Checks(new ReplyStore(directory, Guid.NewGuid().ToString("N")), owner);
                return suite.tests;
            }
        }

        private void Assert(bool valid, string code)
        {
            if (!valid) throw new InvalidOperationException(code);
            tests++;
        }

        private DesktopTurn Turn(int number, string message, DesktopScope target = null, bool baseline = false, int binding = 1)
        {
            var selected = target ?? scope;
            var view = new Snapshot("fixture", new Bubble(true, "private-history"), new Bubble(false, message));
            var turn = new DesktopTurn(selected, IntPtr.Zero, number, view, stop.Token, baseline);
            if (!selected.Synthetic)
                turn.Identity = new VerifiedIdentity("mock", selected.Account, selected.Contact, selected.Group, "", binding,
                    number, number, stop.Token, () => Thread.CurrentThread.ManagedThreadId == ui);
            return turn;
        }

        private static T Wait<T>(Task<T> task)
        {
            var context = SynchronizationContext.Current;
            var watch = Stopwatch.StartNew();
            while (!task.IsCompleted && watch.ElapsedMilliseconds < 3500)
            {
                Application.DoEvents();
                SynchronizationContext.SetSynchronizationContext(context);
                Thread.Sleep(5);
            }
            if (!task.IsCompleted) throw new TimeoutException();
            return task.GetAwaiter().GetResult();
        }

        private Task<byte[]> Post(HttpWebRequest request, byte[] body, CancellationToken token)
        {
            Interlocked.Increment(ref requests);
            payload = Encoding.UTF8.GetString(body);
            if (delayed != null) return delayed.Task;
            if (respond != null) respond();
            const string answer = @"{""candidates"":[{""body"":""您好呀！"",""tone"":""简短""},{""body"":""嗨！"",""tone"":""随和""}],
                ""recommended"":1,""judgment"":""问候"",""basis"":""来信"",""citations"":[],""risk"":""无"",""decision"":""review"",""next"":""核对""}";
            string content = System.Web.HttpUtility.JavaScriptStringEncode(answer, true);
            return Task.FromResult(Encoding.UTF8.GetBytes("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":" +
                content + "}}],\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":50}}"));
        }

        private Task<bool> Prompt(IWin32Window owner, ReplyPreview plan, CancellationToken token, string notice)
        {
            prompts++;
            using (var dialog = new ReplyConsent(plan, token, notice))
            {
                Assert(notice.Contains(scope.Contact) && notice.Contains(scope.Account) && notice.Contains("30 分钟") &&
                    dialog.Request.Text == plan.Payload && !dialog.Submit.Enabled && plan.EstimatedYuan > 0 &&
                    plan.Data == ReplyData.Messages && plan.Settings.Endpoint.Contains(".invalid"), "preview");
            }
            return Task.FromResult(allowed);
        }

        private void Supply(DesktopTurn turn, ReplyContext context)
        {
            reads++;
            context.Evidence = new[] { new ReplyEvidence("store", version, "1", "private-evidence") };
            context.Profile = "private-profile";
        }

        private void Checks(ReplyStore store, Form owner)
        {
            scope = new DesktopScope("account-mock", "peer-mock", false, false, stop.Token);
            var settings = new ReplySettings { Provider = "mock", Region = "test", Retention = "none", Model = "mock",
                Endpoint = "https://managed.invalid/v1", InputYuanPerMillion = 10, OutputYuanPerMillion = 20, DailyLimitYuan = 10 };
            store.Configure(settings, "fake-only");
            var service = new CloudReplyService(store, Post);
            var adapter = new DesktopReplies(Supply, account => service, Prompt, TimeSpan.FromMinutes(1));
            var demo = new DesktopScope("demo", "alpha", false, true, stop.Token);
            var first = Wait(adapter.GenerateManagedAsync(Turn(1, "你好", demo)));
            var other = Wait(adapter.GenerateManagedAsync(Turn(2, "谢谢", demo)));
            Assert(first.First != other.First && other.First.Contains("不客气") && first.Basis.Contains("演练") &&
                requests == 0 && reads == 0 && prompts == 0, "offline");
            var follow = new DesktopTurn(demo, IntPtr.Zero, 1, new Snapshot("fixture", new Bubble(false, "那家呢"),
                new Bubble(false, "周六开吗")), stop.Token, false);
            var shop = Wait(adapter.GenerateAsync(follow, "直接", null));
            Assert(shop.First.Contains("那家店") && shop.Basis.Contains("门店") && shop.First !=
                Wait(adapter.GenerateAsync(Turn(2, "报价还能便宜吗", demo), "直接", null)).First, "follow-up");
            var initial = Turn(1, "你好");
            var next = Turn(2, "您好");
            Assert(Wait(adapter.GenerateManagedAsync(next)).First == "" && prompts == 0, "no-consent");
            Assert(!Wait(adapter.AuthorizeManagedAsync(initial, owner)) && prompts == 1, "declined");
            allowed = true;
            var group = new DesktopScope(scope.Account, scope.Contact, true, false, stop.Token);
            Assert(!Wait(adapter.AuthorizeManagedAsync(Turn(1, "你好", group), owner)), "group");
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)) && adapter.IsManagedCurrent(initial), "granted");
            Assert(Wait(adapter.GenerateManagedAsync(initial)).First == "", "old-round");
            Assert(Wait(adapter.GenerateManagedAsync(Turn(2, "验证码"))).First == "", "unsafe");
            Assert(Wait(adapter.GenerateManagedAsync(Turn(2, "您好", null, true))).First == "" && requests == 0, "baseline");
            var generated = Wait(adapter.GenerateManagedAsync(next));
            Assert(generated.First == "您好呀！" && requests == 1 && payload.Contains("您好") && !payload.Contains("private-") &&
                !payload.Contains(scope.Contact) && !payload.Contains(scope.Account), "cloud");
            Assert(Wait(adapter.GenerateManagedAsync(next)).First == "" && requests == 1, "dedupe");
            respond = () => version = "v2";
            Assert(Wait(adapter.GenerateManagedAsync(Turn(3, "你好"))).First == "" && requests == 2 &&
                !adapter.IsManagedCurrent(next), "evidence-in-flight");
            respond = null;
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)), "renew");
            version = "v3";
            Assert(Wait(adapter.GenerateManagedAsync(next)).First == "" && requests == 2, "evidence-before");
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)), "fresh");
            adapter.InvalidateManaged(scope);
            Assert(!adapter.IsManagedCurrent(next), "invalidated");
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)), "again");
            Assert(Wait(adapter.GenerateManagedAsync(Turn(2, "你好", null, false, 2))).First == "" && requests == 2, "binding");
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)), "before-revoke");
            adapter.RevokeManaged();
            Assert(!adapter.IsManagedCurrent(next), "revoked");
            var expiring = new DesktopReplies(Supply, account => service, Prompt, TimeSpan.FromMilliseconds(40));
            Assert(Wait(expiring.AuthorizeManagedAsync(initial, owner)), "short");
            Thread.Sleep(120);
            Assert(Wait(expiring.GenerateManagedAsync(next)).First == "" && requests == 2, "expired");
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)), "before-config");
            store.Configure(settings, "changed-mock");
            Assert(!adapter.IsManagedCurrent(next), "provider");
            settings.DailyLimitYuan = 0;
            store.Configure(settings, "changed-mock");
            Assert(!Wait(adapter.AuthorizeManagedAsync(initial, owner)) && requests == 2, "budget");
            settings.DailyLimitYuan = 10;
            store.Configure(settings, "fake-only");
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)), "rate-grant");
            var rateFirst = Wait(adapter.GenerateManagedAsync(next));
            Assert(rateFirst.First.Length > 0, "rate-first:" + rateFirst.Risk);
            var rateSecond = Wait(adapter.GenerateManagedAsync(Turn(3, "您好")));
            Assert(rateSecond.First.Length > 0, "rate-second:" + rateSecond.Risk);
            Assert(Wait(adapter.GenerateManagedAsync(Turn(4, "您好"))).First == "" && requests == 4, "rate");
            Assert(Wait(adapter.AuthorizeManagedAsync(Turn(4, "您好"), owner)), "in-flight-grant");
            delayed = new TaskCompletionSource<byte[]>();
            var pending = adapter.GenerateManagedAsync(Turn(5, "你好"));
            Assert(SpinWait.SpinUntil(() => Volatile.Read(ref requests) == 5, 2000), "dispatched");
            adapter.RevokeManaged();
            Assert(Wait(pending).First == "" && !adapter.IsManagedCurrent(next), "revoked-in-flight");
            delayed.SetResult(new byte[0]);
        }
    }
}
#endif
