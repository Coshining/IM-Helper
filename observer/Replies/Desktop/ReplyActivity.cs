#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IMHelper.App
{
    internal sealed class ReplyOwner
    {
        internal readonly string Plugin, Account, Contact;
        internal readonly bool Group;
        internal readonly Tuple<string, string, string, bool> Key;

        internal ReplyOwner(VerifiedIdentity identity)
        {
            Plugin = identity.Plugin;
            Account = identity.Account;
            Contact = identity.Contact;
            Group = identity.Group;
            Key = Tuple.Create(Plugin, Account, Contact, Group);
            if (new[] { Plugin, Account, Contact }.Any(value => string.IsNullOrWhiteSpace(value) ||
                value.Length > 256 || value.Trim() != value || value.Any(char.IsControl))) throw new ArgumentException();
        }
    }

    internal sealed class ReplyActivity : IDisposable
    {
        private readonly DesktopReplies adapter;
        private readonly CancellationTokenSource lifetime;
        internal readonly ReplyOwner Owner;
        internal readonly CancellationToken Stop;

        internal ReplyActivity(DesktopReplies adapter, DesktopTurn turn, CancellationToken access)
        {
            this.adapter = adapter;
            Owner = new ReplyOwner(turn.Identity);
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(access, turn.Scope.PrivacyToken(Owner.Plugin),
                turn.Scope.Stop, turn.Stop, turn.Identity.Revoked);
            Stop = lifetime.Token;
        }

        internal void Cancel()
        {
            try { lifetime.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            adapter.Release(this);
            lifetime.Dispose();
        }
    }

    internal sealed partial class DesktopReplies
    {
        private readonly HashSet<ReplyActivity> activities = new HashSet<ReplyActivity>();
        internal Func<ReplyOwner, CancellationToken> Access = owner => CancellationToken.None;

        internal ReplyActivity Track(DesktopTurn turn)
        {
            if (turn.Scope.Synthetic || !turn.Verified) throw new OperationCanceledException();
            lock (activities)
            {
                var token = Access(new ReplyOwner(turn.Identity));
                token.ThrowIfCancellationRequested();
                var activity = new ReplyActivity(this, turn, token);
                activities.Add(activity);
                return activity;
            }
        }

        internal void Release(ReplyActivity activity)
        {
            lock (activities) activities.Remove(activity);
        }

        internal bool DrainReplies(Func<ReplyOwner, bool> matches, bool cancel)
        {
            ReplyActivity[] matching;
            lock (activities) matching = activities.Where(activity => matches(activity.Owner)).ToArray();
            if (cancel)
            {
                RevokeMatching(matches);
                foreach (var activity in matching) activity.Cancel();
            }
            lock (activities) return !activities.Any(activity => matches(activity.Owner)) &&
                !grants.Values.Any(item => matches(item.Owner));
        }
    }
}
#endif
