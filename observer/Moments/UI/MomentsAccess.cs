using System;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Moments
{
    internal sealed class MomentsAccess : IDisposable
    {
        readonly object gate = new object();
        readonly string account;
        readonly DesktopScope scope;
        readonly CancellationTokenSource lifetime;
        internal readonly CancellationToken Stop;
        Vault store;
        bool closed, disposed;
#if IMHELPER_APP
        PrivateSuggestion bound;
#endif

        internal MomentsAccess(string account, CancellationToken stop, DesktopScope scope)
        {
            this.account = account;
            this.scope = scope;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop,
                scope == null ? CancellationToken.None : scope.PrivacyToken("weixin"));
            Stop = lifetime.Token;
        }

        internal bool Allowed { get { return !Stop.IsCancellationRequested && (scope == null || scope.CanAccess("weixin")); } }

        internal Book Open(string root)
        {
            if (!Allowed) throw new OperationCanceledException();
            lock (gate)
            {
                Stop.ThrowIfCancellationRequested();
                if (closed) throw new OperationCanceledException();
                store = new Vault(root, account);
                return store.Read();
            }
        }

        internal void Write(Book book)
        {
            if (!Allowed) throw new OperationCanceledException();
            lock (gate)
            {
                Stop.ThrowIfCancellationRequested();
                if (closed) throw new OperationCanceledException();
                store.Write(book);
            }
        }

#if IMHELPER_APP
        internal bool Track(PrivateSuggestion grant, Func<bool> permitted)
        {
            lock (gate)
            {
                if (closed || Stop.IsCancellationRequested || grant.Stop.IsCancellationRequested ||
                    (permitted != null && !permitted())) return false;
                bound = grant;
                return true;
            }
        }

        internal void Forget(PrivateSuggestion grant)
        {
            lock (gate) { if (bound == grant) bound = null; }
        }

        internal bool RevokeMatching(Func<VerifiedIdentity, bool> matches, Func<string, bool> accountCovered)
        {
            PrivateSuggestion pending;
            bool close = accountCovered(account);
            lock (gate)
            {
                pending = bound;
                if (!close && (pending == null || !matches(pending.Owner))) return true;
                if (close) CloseStore();
            }
            if (close && !Stop.IsCancellationRequested) lifetime.Cancel();
            if (pending != null) pending.Cancel();
            return (pending == null || pending.Stop.IsCancellationRequested) && (!close || Stop.IsCancellationRequested);
        }
#endif

        void CloseStore()
        {
            closed = true;
            if (store != null) { store.Dispose(); store = null; }
        }

        public void Dispose()
        {
            lock (gate) { if (disposed) return; disposed = true; CloseStore(); }
            lifetime.Cancel(); lifetime.Dispose();
        }
    }
}
