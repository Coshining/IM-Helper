using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace IMHelper.App
{
    internal enum DesktopPriority { Moments, History, Unread, Managed, Confirm }

    internal sealed class DesktopGate
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct LastInput { internal uint Size, Tick; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
        private static uint? ReadInput()
        {
            var input = new LastInput { Size = 8 };
            return GetLastInputInfo(ref input) ? input.Tick : (uint?)null;
        }

        private readonly Func<uint?> input;
        private Lease current;
        internal DesktopGate() : this(ReadInput) { }
        internal DesktopGate(Func<uint?> input) { this.input = input; }

        internal Lease TryEnter(DesktopPriority priority, CancellationToken stop, bool requireIdle = false)
        {
            lock (this)
            {
                var sample = input();
                if (!stop.CanBeCanceled || stop.IsCancellationRequested || !sample.HasValue ||
                    (requireIdle && unchecked((uint)Environment.TickCount - sample.Value) < 30000)) return null;
                if (current != null)
                {
                    if (priority > current.Priority) current.Yield();
                    return null;
                }
                return current = new Lease(this, priority, stop, sample.Value);
            }
        }

        internal void Pause() { lock (this) { if (current != null) current.Yield(); } }
        internal bool Idle { get { lock (this) return current == null; } }

        internal sealed class Lease : IDisposable
        {
            private readonly DesktopGate owner;
            private readonly CancellationToken stop;
            private readonly uint sample;
            private volatile bool yielded;
            internal readonly DesktopPriority Priority;
            internal Lease(DesktopGate owner, DesktopPriority priority, CancellationToken stop, uint sample)
            {
                this.owner = owner; Priority = priority; this.stop = stop; this.sample = sample;
            }
            internal void Yield() { yielded = true; }
            internal bool Valid
            {
                get
                {
                    if (stop.IsCancellationRequested || owner.input() != sample) Yield();
                    return !yielded;
                }
            }
            public void Dispose()
            {
                Yield();
                lock (owner) { if (owner.current == this) owner.current = null; }
            }
        }
    }
}
