#if IMHELPER_APP
using System;
using System.Threading;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed class WriteGuard : IDisposable
    {
        private readonly DesktopTurn turn;
        private readonly VerifiedIdentity identity;
        private readonly DesktopGate.Lease lease;
        private readonly CancellationToken stop;
        private readonly IClock clock;
        private readonly DateTime expires;
        private readonly Func<bool> verify;
        private readonly int thread;
        private bool checking;
        private volatile bool closed;

        internal WriteGuard(DesktopTurn turn, IMHelper.Decisions.Snapshot state, DesktopGate.Lease lease,
            CancellationToken stop, IClock clock, Func<bool> verify)
        {
            this.turn = turn; identity = turn.Identity; this.lease = lease; this.stop = stop;
            this.clock = clock; this.verify = verify; thread = Thread.CurrentThread.ManagedThreadId;
            expires = state.Preview.ExpiresUtc;
            if (state.Status == Stage.Countdown && state.ManagedUntilUtc < expires) expires = state.ManagedUntilUtc;
        }

        private bool Current()
        {
            return !closed && !stop.IsCancellationRequested && identity != null && turn.Identity == identity &&
                turn.Verified && turn.Scope.CanAccess(identity.Plugin) && clock.UtcNow < expires && lease.Valid;
        }

        internal bool Check()
        {
            if (Thread.CurrentThread.ManagedThreadId != thread || checking || closed) { closed = true; return false; }
            checking = true;
            try
            {
                if (Current() && verify() && Current()) return true;
            }
            catch (Exception) { closed = true; }
            finally { checking = false; }
            closed = true;
            return false;
        }

        public void Dispose() { closed = true; }
    }
}
#endif
