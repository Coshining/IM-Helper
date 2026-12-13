using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IMHelper.Learning
{
    internal sealed class LearningAccess
    {
        readonly List<Session> sessions = new List<Session>();
        readonly List<Func<LearningScope, bool>> blocked = new List<Func<LearningScope, bool>>();

        internal Session Open(LearningScope owner, CancellationToken stop, CancellationToken privacy)
        {
            lock (sessions)
            {
                if (owner == null || blocked.Any(matches => matches(owner))) throw new OperationCanceledException();
                stop.ThrowIfCancellationRequested(); privacy.ThrowIfCancellationRequested();
                var session = new Session(this, owner, stop, privacy);
                sessions.Add(session);
                return session;
            }
        }

        internal bool Drain(Func<LearningScope, bool> matches)
        {
            Session[] current;
            lock (sessions)
            {
                blocked.Add(matches);
                current = sessions.Where(item => matches(item.Scope)).ToArray();
                foreach (var item in current) item.Closed = true;
            }
            foreach (var item in current) item.Stop.Cancel();
            lock (sessions)
            {
                foreach (var item in current.Where(item => item.Active == 0)) sessions.Remove(item);
                return current.All(item => item.Active == 0);
            }
        }

        internal sealed class Session : IDisposable
        {
            readonly LearningAccess parent;
            internal readonly LearningScope Scope;
            internal readonly CancellationTokenSource Stop;
            internal int Active;
            internal bool Closed;

            internal Session(LearningAccess parent, LearningScope scope, CancellationToken stop, CancellationToken privacy)
            {
                this.parent = parent; Scope = scope;
                Stop = CancellationTokenSource.CreateLinkedTokenSource(stop, privacy);
            }

            internal void Run(Action action)
            {
                lock (parent.sessions)
                {
                    if (Closed) throw new OperationCanceledException();
                    Stop.Token.ThrowIfCancellationRequested();
                    Active++;
                }
                try { action(); }
                finally
                {
                    lock (parent.sessions)
                    {
                        Active--;
                        if (Closed && Active == 0) parent.sessions.Remove(this);
                    }
                }
            }

            public void Dispose()
            {
                lock (parent.sessions)
                {
                    Closed = true;
                    if (Active == 0) parent.sessions.Remove(this);
                }
                Stop.Cancel();
            }
        }
    }
}
