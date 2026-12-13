using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.Privacy
{
    internal sealed class Callbacks
    {
        private readonly int milliseconds;
        private readonly Dictionary<int, Task> pending = new Dictionary<int, Task>();
        private readonly Dictionary<CancellationTokenSource, Task<bool>> cancellations =
            new Dictionary<CancellationTokenSource, Task<bool>>();

        internal Callbacks(int milliseconds)
        {
            if (milliseconds < 1) throw new ArgumentOutOfRangeException("milliseconds");
            this.milliseconds = milliseconds;
        }

        internal bool Cancel(CancellationTokenSource[] sources)
        {
            var tasks = sources.Select(source => {
                Task<bool> pendingCancel;
                if (cancellations.TryGetValue(source, out pendingCancel)) return pendingCancel;
                var task = Task.Factory.StartNew(() => {
                    try { source.Cancel(); return true; }
                    catch (AggregateException) { return false; }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                cancellations.Add(source, task);
                return task;
            }).ToArray();
            if (!Task.WaitAll(tasks, milliseconds)) return false;
            bool ok = true;
            foreach (var source in sources)
            {
                ok &= cancellations[source].Result;
                cancellations.Remove(source);
            }
            return ok;
        }

        internal CleanupFailure Invoke<T>(int slot, Func<CancellationToken, T> callback, out T result)
        {
            result = default(T);
            Task old;
            if (pending.TryGetValue(slot, out old) && !old.IsCompleted) return CleanupFailure.Timeout;
            var stop = new CancellationTokenSource();
            var task = Task.Factory.StartNew(() => callback(stop.Token), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            pending[slot] = task;
            try
            {
                if (!task.Wait(milliseconds))
                {
                    Task.Factory.StartNew(() => {
                        try { stop.Cancel(); } catch (AggregateException) { }
                        try { task.Wait(); } catch (AggregateException) { }
                        stop.Dispose();
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    return CleanupFailure.Timeout;
                }
                result = task.Result;
                stop.Dispose();
                return CleanupFailure.None;
            }
            catch (AggregateException)
            {
                stop.Dispose();
                return CleanupFailure.Callback;
            }
        }
    }
}
