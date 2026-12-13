#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed partial class DecisionRouter : IDesktopActions, IDecisionFeed
    {
        internal const string DrillPlugin = "demo";
        private readonly Dictionary<Tuple<bool, string, string, bool>, DesktopAdapter> sessions =
            new Dictionary<Tuple<bool, string, string, bool>, DesktopAdapter>();
        private readonly Dictionary<Tuple<bool, string>, DecisionEngine> accounts =
            new Dictionary<Tuple<bool, string>, DecisionEngine>();
        private readonly DesktopModules modules;
        private readonly string root;
        private readonly IClock clock;

        internal DecisionRouter(DesktopModules modules, string directory = null, IClock clock = null)
        {
            this.modules = modules;
            this.clock = clock ?? new SystemClock();
            root = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "IM-Helper", "Decisions");
        }

        private DecisionEngine Account(DesktopScope scope)
        {
            lock (accounts) return OpenAccount(scope);
        }

        private DecisionEngine OpenAccount(DesktopScope scope)
        {
            var key = Tuple.Create(scope.Synthetic, scope.Account);
            DecisionEngine engine;
            if (!accounts.TryGetValue(key, out engine))
            {
                string path = Path.Combine(root, scope.Synthetic ? "demo" : "accounts");
                accounts.Add(key, engine = new DecisionEngine(path, scope.Account, clock));
            }
            return engine;
        }

        internal DesktopAdapter For(DesktopScope scope)
        {
            lock (accounts) return GetAdapter(scope);
        }

        private DesktopAdapter GetAdapter(DesktopScope scope)
        {
            var key = Tuple.Create(scope.Synthetic, scope.Account, scope.Contact, scope.Group);
            DesktopAdapter adapter;
            if (!sessions.TryGetValue(key, out adapter))
                sessions.Add(key, adapter = new DesktopAdapter(modules, root, clock, Account));
            return adapter;
        }

        public int Pending { get { return sessions.Values.Sum(session => session.Pending); } }
        public int Managed { get { return sessions.Values.Sum(session => session.Managed); } }
        public string BlockReason(DesktopTurn turn, DesktopAction action)
        {
            return turn == null ? "尚未核验会话" : For(turn.Scope).BlockReason(turn, action);
        }
        public Task<string> ExecuteAsync(DesktopTurn turn, DesktopAction action, string body, Func<bool> recheck)
        {
            return turn == null ? Task.FromResult("尚未核验会话") : For(turn.Scope).ExecuteAsync(turn, action, body, recheck);
        }
        public void Incoming(DesktopTurn turn, Func<bool> recheck, Action<string> status)
        {
            if (turn != null) For(turn.Scope).Incoming(turn, recheck, status);
        }
        public void Invalidate(DesktopTurn turn)
        {
            if (turn != null) For(turn.Scope).Invalidate(turn);
        }
        internal bool RevokeSource(DesktopScope scope, string sourceId)
        {
            DecisionEngine engine = Account(scope);
            return engine.RevokeSource(scope.Contact, sourceId);
        }
        public void Pause()
        {
            foreach (var engine in accounts.Values) engine.StopAll(IMHelper.Decisions.Pause.Global);
            foreach (var adapter in sessions.Values) adapter.Pause();
            lock (accounts)
            {
                foreach (var engine in accounts.Values) engine.Dispose();
                sessions.Clear(); accounts.Clear();
            }
            var consent = modules.Replies as IManagedReplyConsent;
            if (consent != null) consent.RevokeManaged();
        }
    }
}
#endif
