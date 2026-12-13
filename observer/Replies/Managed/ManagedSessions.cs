#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IMHelper.Replies;
using ScopeKey = System.Tuple<string, string, string, bool>;

namespace IMHelper.App
{
    internal sealed partial class DesktopReplies
    {
        private readonly Dictionary<ScopeKey, ManagedGrant> grants = new Dictionary<ScopeKey, ManagedGrant>();
        private readonly Dictionary<ScopeKey, ReplyActivity> authorizing = new Dictionary<ScopeKey, ReplyActivity>();

        private ManagedGrant FindGrant(DesktopTurn turn)
        {
            if (turn == null || turn.Identity == null || turn.Scope == null || turn.Scope.Synthetic) return null;
            var proof = turn.Identity;
            var key = Tuple.Create(proof.Plugin, proof.Account, proof.Contact, proof.Group);
            ManagedGrant found;
            lock (activities) return grants.TryGetValue(key, out found) && found.Scope == turn.Scope ? found : null;
        }

        private bool BeginConsent(ReplyActivity activity)
        {
            ManagedGrant previous;
            var key = activity.Owner.Key;
            lock (activities)
            {
                if (activity.Stop.IsCancellationRequested || authorizing.ContainsKey(key)) return false;
                authorizing.Add(key, activity);
                if (grants.TryGetValue(key, out previous)) grants.Remove(key);
            }
            if (previous != null) previous.Dispose();
            return true;
        }

        private void RevokeMatching(Func<ReplyOwner, bool> matches)
        {
            ManagedGrant[] removed;
            ReplyActivity[] prompts;
            lock (activities)
            {
                removed = grants.Values.Where(item => matches(item.Owner)).ToArray();
                foreach (var item in removed) grants.Remove(item.Owner.Key);
                prompts = authorizing.Values.Where(item => matches(item.Owner)).ToArray();
                foreach (var item in prompts) authorizing.Remove(item.Owner.Key);
            }
            foreach (var item in removed) item.Dispose();
            foreach (var item in prompts) item.Cancel();
        }

        public void RevokeManaged() { RevokeMatching(owner => true); }

        public void RevokeManaged(DesktopTurn turn)
        {
            if (turn == null || turn.Identity == null || turn.Scope == null || turn.Scope.Synthetic) return;
            var proof = turn.Identity;
            if (proof.Account != turn.Scope.Account || proof.Contact != turn.Scope.Contact || proof.Group != turn.Scope.Group) return;
            var key = Tuple.Create(proof.Plugin, proof.Account, proof.Contact, proof.Group);
            RevokeMatching(owner => owner.Key.Equals(key));
        }

        internal void InvalidateManaged(DesktopScope changed)
        {
            if (changed == null || changed.Synthetic) return;
            RevokeMatching(owner => owner.Account == changed.Account && owner.Contact == changed.Contact &&
                owner.Group == changed.Group && (changed.VerifiedPlugin == null || owner.Plugin == changed.VerifiedPlugin));
        }

        private void Drop(ManagedGrant active)
        {
            lock (activities)
            {
                ManagedGrant current;
                if (!grants.TryGetValue(active.Owner.Key, out current) || current != active) return;
                grants.Remove(active.Owner.Key);
            }
            active.Dispose();
        }
    }
}
#endif
