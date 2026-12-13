using System;
using System.Threading;
using IMHelper.App;
using IMHelper.Decisions;
using IMHelper.WeixinDevice;

internal static partial class Checks
{
    private sealed class Replay : IChatDevice
    {
        internal Reading Frame = Sample();
        internal string Draft = "";
        internal int Clicks;
        internal int Fault;
        public Reading Read() { return Frame; }
        public string Input(Reading frame) { return Fault == 2 ? null : Draft; }
        public bool Fill(Reading frame, string text, Func<bool> allowed)
        {
            if (Input(frame) != "" || !allowed()) return false;
            Draft = Fault == 3 ? "混合草稿" : text;
            return true;
        }
        public bool Invoke(Reading frame, string text, Func<bool> allowed)
        {
            if (Input(frame) != text || !allowed()) return false;
            Clicks++;
            return true;
        }
        public Echo Observe(Reading frame)
        {
            return new Echo { Position = frame.Tail + (Fault == 10 ? 0 : 1), Target = frame.Target,
                Body = Fault == 11 ? "其他" : Draft, FromSelf = Fault != 12,
                Kind = Fault == 13 ? EchoKind.FailureMarker : EchoKind.NewSelfBubble };
        }
    }

    private static void Submissions()
    {
        for (int index = 0; index < 1000; index++)
        using (var stop = new CancellationTokenSource())
        {
            int fault = index % 16;
            var device = new Replay { Fault = fault, Draft = fault == 1 ? "草稿" : "" };
            var driver = new WriteDriver(scope => device);
            var range = new DesktopScope("acct", "group", true, false, stop.Token);
            using (var chat = driver.Bind(range))
            {
                Check(chat.Current.Baseline, "first");
                device.Frame = Sample(index + 2);
                var current = chat.Current;
                var turn = new DesktopTurn(range, current.Window, current.Generation, current.View, stop.Token,
                    current.Baseline) { Identity = current.Identity };
                var context = driver.Inspect(turn);
                var review = Policy.Review(context.Round, null, true, DateTime.UtcNow);
                var preview = new Preview(context.Target, "合成\r\n😀" + index, review, DateTime.UtcNow.AddMinutes(1));
                var intent = Guid.NewGuid();
                if (fault == 4) device.Frame = Sample(index + 3);
                var prepared = driver.Prepare(turn, intent, preview, stop.Token);
                if (fault >= 1 && fault <= 4)
                {
                    Check(prepared == null && device.Clicks == 0 && device.Draft ==
                        (fault == 1 ? "草稿" : fault == 3 ? "混合草稿" : ""), "draft");
                    continue;
                }
                Check(prepared != null && prepared.ExactReadback == preview.Body, "prepare");
                var operation = new Operation { Id = intent, Target = context.Target, Digest = preview.Digest,
                    Source = Authority.Managed, Status = Stage.Submitting, StartedUtc = DateTime.UtcNow,
                    TailPosition = prepared.TailPosition, ExpiresUtc = preview.ExpiresUtc };
                if (fault != 5) Check(driver.Inspect(turn).HostCheck != null, "host");
                if (fault == 6) operation.Digest = "wrong";
                if (fault == 7) device.Draft += "手动";
                if (fault == 8) driver.Cancel(intent);
                if (fault == 9) stop.Cancel();
                if (fault == 14) device.Frame = Sample(index + 3);
                if (fault == 15) operation.Source = Authority.None;
                var result = driver.CommitAsync(turn, operation, stop.Token).Result;
                Check(driver.CommitAsync(turn, operation, stop.Token).Result == null &&
                    driver.Prepare(turn, intent, preview, stop.Token) == null, "duplicate");
                Check(device.Clicks == (fault == 0 || (fault >= 10 && fault <= 13) ? 1 : 0), "clicks");
                if (fault == 0 || fault == 13) Check(result != null && result.Operation == intent &&
                    result.Kind == (fault == 0 ? EchoKind.NewSelfBubble : EchoKind.FailureMarker), "echo");
                else Check(result == null, "unknown");
            }
        }
        Console.WriteLine("synthetic 1000 replay rounds / 16 interleavings pass");
    }
}
