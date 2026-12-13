#if IMHELPER_APP
using System;
using System.Threading;
using IMHelper.App;

namespace IMHelper.WeixinDevice
{
    internal sealed class PreviewSession : IDesktopObserver
    {
        private readonly DesktopScope scope;
        private readonly Func<bool> allowed;
        private readonly CancellationTokenSource stop;
        private Func<DailyPreview> read;
        private Func<DailyPreview, bool> check;
        private IDisposable source;
        private DailyPreview active;
        private ObservedChat current;
        private DateTime next;
        private int generation, reading;
        private volatile bool disposed;
        private VisibleMessages visible;
        internal string Status { get; private set; }
        internal bool Busy { get { return Volatile.Read(ref reading) != 0; } }
        internal bool Quiescent { get { return !Busy && (disposed || stop.IsCancellationRequested || source == null); } }

        internal PreviewSession(DesktopScope scope, Func<bool> allowed)
        {
            this.scope = scope; this.allowed = allowed;
            stop = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop, scope.PrivacyToken(VerifiedChat.Plugin));
            Status = "未配对。请在微信设备页确认观察范围。";
        }

        internal bool Available
        {
            get { return !disposed && !stop.IsCancellationRequested && !scope.Synthetic && !WindowGrant.Restricted(scope) &&
                scope.CanAccess(VerifiedChat.Plugin) && allowed(); }
        }

        internal void Attach(DailyGrant grant)
        {
            if (!Available || grant == null || source != null || !grant.Allows(DailyChannel.Uia)) return;
            visible = new VisibleMessages(() => Available && grant.Allows(DailyChannel.Uia));
            var observation = DailyObservation.Open(scope, grant, DailyChannel.Uia, visible.Read);
            if (observation == null) { Status = "无法建立同窗观察，需重新配对。"; return; }
            Attach(observation, observation.Read, observation.Recheck);
        }

        internal void Attach(IDisposable observation, Func<DailyPreview> sample, Func<DailyPreview, bool> recheck)
        {
            if (!Available || source != null) { observation.Dispose(); return; }
            source = observation; read = sample; check = recheck;
            Status = "仅本窗临时配对 · 等待两帧一致的可见消息";
        }

        private ObservedChat Clear()
        {
            active = null; current = null;
            return null;
        }

        public ObservedChat Current
        {
            get
            {
                if (!Available || read == null) return Clear();
                if (active != null && active.Revoked.IsCancellationRequested) return Clear();
                if (DateTime.UtcNow < next) return active != null && !active.Revoked.IsCancellationRequested ? current : Clear();
                next = DateTime.UtcNow.AddMilliseconds(650);
                Interlocked.Increment(ref reading);
                try
                {
                    var preview = Available ? read() : null;
                    if (preview == null || !Available || preview.Revoked.IsCancellationRequested || preview.Channel != DailyChannel.Uia)
                    {
                        Status = visible != null && visible.Status != null && !visible.Status.StartsWith("本机临时预览") ?
                            visible.Status : "未取得双帧证据，检查遮挡和窗口状态。";
                        return Clear();
                    }
                    if (preview == active) return current;
                    var view = preview.View;
                    if (view == null || view.Rows.Length != 1 || preview.Target.IsAssistant || preview.Target.Kind != Kind.Chat ||
                        preview.Target.Caption != view.Title || !Available) return Clear();
                    active = preview;
                    Status = "临时预览 · 方向仅供参考，账号及联系人未核验，禁用入库、上传和托管。";
                    return current = new ObservedChat(view, preview.Target.Handle, ++generation, true, null);
                }
                finally { Interlocked.Decrement(ref reading); }
            }
        }

        public bool Recheck(ObservedChat chat)
        {
            if (chat == null || chat != current || active == null || !Available) return false;
            Interlocked.Increment(ref reading);
            try
            {
                if (!active.Revoked.IsCancellationRequested && check(active) && Available) return true;
                Clear(); return false;
            }
            finally { Interlocked.Decrement(ref reading); }
        }

        internal void Revoke() { if (!disposed) stop.Cancel(); }
        public void Dispose()
        {
            if (disposed) return;
            Revoke(); disposed = true; Clear();
            if (source != null) source.Dispose();
            stop.Dispose();
        }
    }
}
#endif
