using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.Replies
{
    internal delegate Task<byte[]> ReplyPost(HttpWebRequest request, byte[] payload, CancellationToken token);

    internal static class ReplyHttp
    {
        internal static HttpWebRequest Create(ReplyStore.State state, int size)
        {
            var request = WebRequest.CreateHttp(state.Settings.Endpoint);
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.ContentLength = size;
            request.AllowAutoRedirect = false;
            request.UseDefaultCredentials = false;
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + state.Token;
            request.Timeout = request.ReadWriteTimeout = state.Settings.TimeoutMilliseconds;
            return request;
        }

        internal static async Task<byte[]> PostAsync(HttpWebRequest request, byte[] payload, CancellationToken token)
        {
            using (token.Register(request.Abort))
            {
                token.ThrowIfCancellationRequested();
                using (var stream = await request.GetRequestStreamAsync().ConfigureAwait(false))
                    await stream.WriteAsync(payload, 0, payload.Length, token).ConfigureAwait(false);
                using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                {
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new WebException("HTTP", null, WebExceptionStatus.ProtocolError, response);
                    if (response.ContentLength > ReplyParser.MaxBytes) throw new InvalidDataException();
                    using (var input = response.GetResponseStream())
                    using (var buffer = new MemoryStream())
                    {
                        byte[] block = new byte[4096];
                        int size;
                        while ((size = await input.ReadAsync(block, 0, block.Length, token).ConfigureAwait(false)) != 0)
                        {
                            if (buffer.Length + size > ReplyParser.MaxBytes) throw new InvalidDataException();
                            buffer.Write(block, 0, size);
                        }
                        return buffer.ToArray();
                    }
                }
            }
        }
    }

    public sealed partial class CloudReplyService
    {
        private readonly ReplyPost post;

        public Task<ReplyResult> GenerateAsync(ReplyPreview preview, ReplyData approved,
            Func<bool> isCurrent, CancellationToken cancellation)
        {
            return Task.Run(async () => {
                var clock = Stopwatch.StartNew();
                ReplyResult result;
                try
                {
                    var revoked = preview == null ? CancellationToken.None : preview.Revoked;
                    using (var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellation, revoked))
                        result = await ExecuteAsync(preview, approved, isCurrent, pending.Token).ConfigureAwait(false);
                    if (revoked.IsCancellationRequested) result = result.Suppress(ReplyStatus.Stale);
                }
                catch (Exception) { result = new ReplyResult(ReplyStatus.StorageError); }
                WriteStatus(result, clock.ElapsedMilliseconds);
                return result;
            });
        }

        private static bool Current(Func<bool> isCurrent)
        {
            try { return isCurrent != null && isCurrent(); }
            catch (Exception) { return false; }
        }

        private static async Task<byte[]> WaitForResponse(Task<byte[]> pending, CancellationToken token)
        {
            var stopped = new TaskCompletionSource<bool>();
            using (token.Register(() => stopped.TrySetResult(true)))
            {
                if (await Task.WhenAny(pending, stopped.Task).ConfigureAwait(false) != pending)
                {
                    ObserveFailure(pending);
                    throw new OperationCanceledException(token);
                }
                return await pending.ConfigureAwait(false);
            }
        }

        private static void ObserveFailure(Task pending)
        {
            pending.ContinueWith(task => task.Exception.Handle(error => true),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        private async Task<ReplyResult> ExecuteAsync(ReplyPreview plan, ReplyData approved,
            Func<bool> isCurrent, CancellationToken cancellation)
        {
            if (plan == null) return new ReplyResult(ReplyStatus.InvalidContext);
            if (plan.Status != ReplyStatus.Ready) return new ReplyResult(plan.Status);
            if (approved != plan.Data || isCurrent == null) return new ReplyResult(ReplyStatus.Denied);
            if (cancellation.IsCancellationRequested) return new ReplyResult(ReplyStatus.Cancelled);
            if (!Current(isCurrent) || Interlocked.Exchange(ref plan.Used, 1) != 0) return new ReplyResult(ReplyStatus.Stale);

            ReplyStore.State snapshot = null;
            var status = ReplyStatus.Stale;
            store.Update(state => {
                if (state.Revision != plan.Revision) return;
                var usage = ReplyUsage.Current(state);
                if (!usage.Allows(state.Settings, plan.EstimatedYuan)) { status = ReplyStatus.BudgetExceeded; return; }
                usage.Reserve(plan.EstimatedYuan);
                snapshot = state;
            });
            if (snapshot == null) return new ReplyResult(status);
            bool submitted = false;
            ReplyResult result;
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timer.CancelAfter(snapshot.Settings.TimeoutMilliseconds);
                try
                {
                    byte[] payload = Encoding.UTF8.GetBytes(plan.Payload);
                    var request = ReplyHttp.Create(snapshot, payload.Length);
                    if (!Current(isCurrent) || store.Read().Revision != plan.Revision)
                        result = new ReplyResult(ReplyStatus.Stale);
                    else
                    {
                        timer.Token.ThrowIfCancellationRequested();
                        submitted = true;
                        var pending = post(request, payload, timer.Token);
                        var response = await WaitForResponse(pending, timer.Token).ConfigureAwait(false);
                        result = ReplyParser.Parse(response, plan.Sources, snapshot.Settings, snapshot.Token);
                        result.HttpStatus = 200;
                    }
                }
                catch (WebException error)
                {
                    using (var response = error.Response as HttpWebResponse)
                    {
                        result = new ReplyResult(response != null ? ReplyStatus.ProviderError :
                            error.Status == WebExceptionStatus.Timeout ? ReplyStatus.Timeout : ReplyStatus.NetworkError);
                        if (response != null) result.HttpStatus = (int)response.StatusCode;
                    }
                }
                catch (InvalidDataException) { result = new ReplyResult(ReplyStatus.InvalidResponse); }
                catch (Exception) { result = new ReplyResult(submitted ? ReplyStatus.NetworkError : ReplyStatus.StorageError); }
                if (timer.IsCancellationRequested) result = result.Suppress(ReplyStatus.Timeout);
            }
            result.ReservedYuan = plan.EstimatedYuan;
            bool stale = true;
            try
            {
                if (!submitted || result.ChargeYuan.HasValue)
                {
                    store.Update(state => {
                        ReplyUsage.Current(state).Settle(snapshot.Usage.Day, plan.EstimatedYuan,
                            result.InputTokens, result.OutputTokens, result.ChargeYuan ?? 0m);
                        stale = state.Revision != plan.Revision;
                    });
                    result.ReservedYuan = 0;
                }
                else stale = store.Read().Revision != plan.Revision;
            }
            catch (Exception) { return result.Suppress(ReplyStatus.StorageError); }
            if (cancellation.IsCancellationRequested) return result.Suppress(ReplyStatus.Cancelled);
            if (stale || !Current(isCurrent)) return result.Suppress(ReplyStatus.Stale);
            return result;
        }

        private static void WriteStatus(ReplyResult result, long elapsed)
        {
            try
            {
                lock (typeof(CloudReplyService))
                {
                    string folder = Path.Combine(Environment.CurrentDirectory, "logs");
                    Directory.CreateDirectory(folder);
                    string file = Path.Combine(folder, "replies.log");
                    if (File.Exists(file) && new FileInfo(file).Length >= 1048576)
                    {
                        File.Copy(file, file + ".1", true);
                        File.Delete(file);
                    }
                    File.AppendAllText(file, string.Format("{0:o} replies-v1 {1:N} {2} ms={3} http={4}{5}",
                        DateTimeOffset.Now, Guid.NewGuid(), result.Status, elapsed, result.HttpStatus, Environment.NewLine));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
