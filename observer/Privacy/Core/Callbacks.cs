using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IMHelper.Privacy
{
    internal sealed class Callbacks
    {
        private readonly int milliseconds;
        private readonly Dictionary<int, Task> pending = new Dictionary<int, Task>();

        internal Callbacks(int milliseconds)
        {
            if (milliseconds < 1) throw new ArgumentOutOfRangeException("milliseconds");
            this.milliseconds = milliseconds;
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
