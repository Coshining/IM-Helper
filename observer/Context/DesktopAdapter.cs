#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Context;
using IMHelper.Replies;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        readonly ContextBridge knowledgeBridge = new ContextBridge();

        partial void RegisterKnowledge()
        {
            Pages.Add("知识库", scope => knowledgeBridge.Open(scope, root =>
                new LibraryPage(scope, knowledgeBridge.EditKnowledge(scope, InvalidateContext))));
            Pages.Add("外部检索", scope => knowledgeBridge.Open(scope, root =>
                new DifyPage(scope, new Dify(root, scope.Account, ContextBridge.Contact(scope)))));
            ContextSources.Add(knowledgeBridge.Supply);
            if (Actions != null) Actions = new ReferenceGuard(Actions, RecheckKnowledge);
        }

        partial void RegisterSkill()
        {
            Pages.Add("对话策略", scope => knowledgeBridge.Open(scope, root =>
                new SkillPage(scope, knowledgeBridge.EditStrategies(scope, InvalidateContext))));
        }

        internal bool RecheckKnowledge(DesktopTurn turn) { return knowledgeBridge.Current(turn); }
    }

    internal sealed class ReferenceGuard : IDesktopActions, IDecisionFeed
    {
        readonly IDesktopActions actions;
        readonly Func<DesktopTurn, bool> current;

        internal ReferenceGuard(IDesktopActions actions, Func<DesktopTurn, bool> current)
        {
            this.actions = actions;
            this.current = current;
        }

        public int Pending { get { return actions.Pending; } }
        public int Managed { get { return actions.Managed; } }
        public void Invalidate(DesktopTurn turn) { actions.Invalidate(turn); }
        public void Pause() { actions.Pause(); }

        bool Valid(DesktopTurn turn)
        {
            return turn != null && (turn.Scope.Synthetic || current(turn));
        }

        static bool NeedsReferences(DesktopAction action)
        {
            return action == DesktopAction.Confirm || action == DesktopAction.Approve || action == DesktopAction.Manage;
        }

        public string BlockReason(DesktopTurn turn, DesktopAction action)
        {
            var reason = actions.BlockReason(turn, action);
            if (!string.IsNullOrEmpty(reason) || !NeedsReferences(action)) return reason;
            return Valid(turn) ? null : "资料或策略已失效，请重新核对。";
        }

        public Task<string> ExecuteAsync(DesktopTurn turn, DesktopAction action, string body, Func<bool> recheck)
        {
            if (!NeedsReferences(action)) return actions.ExecuteAsync(turn, action, body, recheck);
            if (!Valid(turn)) return Task.FromResult("资料或策略已失效，请重新核对。");
            return actions.ExecuteAsync(turn, action, body, () => recheck != null && recheck() && Valid(turn));
        }

        public void Incoming(DesktopTurn turn, Func<bool> recheck, Action<string> status)
        {
            var feed = actions as IDecisionFeed;
            if (feed != null) feed.Incoming(turn, () => recheck != null && recheck() && Valid(turn), status);
        }
    }

    internal sealed class ContextBridge
    {
        sealed class Snapshot
        {
            internal readonly LibraryGrant Grant;
            internal readonly string SkillRevision, Stamp, Query;
            internal Snapshot(LibraryGrant grant, string revision, string stamp, string query)
            {
                Grant = grant; SkillRevision = revision; Stamp = stamp; Query = query;
            }
        }

        readonly ConditionalWeakTable<DesktopTurn, Snapshot> used = new ConditionalWeakTable<DesktopTurn, Snapshot>();
        readonly string root;

        internal ContextBridge(string path = null)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            root = path ?? (string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "IM-Helper", "Context"));
        }

        internal static string Contact(DesktopScope scope)
        {
            return (scope.Group ? "group:" : "chat:") + Input.Required(scope.Contact);
        }

        internal Knowledge EditKnowledge(DesktopScope scope, Action<DesktopScope> invalidate)
        {
            var knowledge = new Knowledge(root, scope.Account, Contact(scope));
            knowledge.Changed += () => invalidate(scope);
            return knowledge;
        }

        internal Strategies EditStrategies(DesktopScope scope, Action<DesktopScope> invalidate)
        {
            var strategies = new Strategies(root, scope.Account, Contact(scope));
            strategies.Changed += () => invalidate(scope);
            return strategies;
        }

        internal Control Open(DesktopScope scope, Func<string, Control> page)
        {
            if (root == null || scope.Synthetic || scope.Stop.IsCancellationRequested)
                return Ui.Label("当前模式不访问本机资料。", 450);
            return page(root);
        }

        internal void Supply(DesktopTurn turn, ReplyContext context)
        {
            if (turn == null || !turn.Verified || root == null) throw new OperationCanceledException();
            var scope = turn.Scope;
            var knowledge = new Knowledge(root, scope.Account, Contact(scope));
            var grant = knowledge.Permission();
            string library = grant.Name, revision;
            var skill = new Strategies(root, scope.Account, Contact(scope)).Resolve(out revision);
            if (library == null && skill == null) return;
            var last = context.Messages.Last();
            if (!last.Incoming || string.IsNullOrWhiteSpace(last.Text)) throw new OperationCanceledException();
            string query = last.Text.Trim(), stamp = null;
            if (library != null)
            {
                var hits = knowledge.Search(library, query).Hits;
                if (hits.Length != 1) throw new ContextError("未命中唯一有效资料，请人工核对。");
                stamp = hits[0].Stamp;
                context.Evidence = hits.Select(hit => new ReplyEvidence(hit.Name, hit.Version, hit.Location, hit.Quote)).ToArray();
            }
            if (skill != null) context.Skill = Trial.Prompt(skill, query);
            used.Remove(turn);
            used.Add(turn, new Snapshot(grant, revision, stamp, query));
        }

        internal bool Current(DesktopTurn turn)
        {
            Snapshot snapshot;
            if (turn == null || !turn.Verified) return false;
            if (!used.TryGetValue(turn, out snapshot)) return true;
            try
            {
                var scope = turn.Scope;
                string revision;
                new Strategies(root, scope.Account, Contact(scope)).Resolve(out revision);
                if (revision != snapshot.SkillRevision) return false;
                var knowledge = new Knowledge(root, scope.Account, Contact(scope));
                if (knowledge.Permission().Revision != snapshot.Grant.Revision) return false;
                if (snapshot.Grant.Name == null) return true;
                var hits = knowledge.Search(snapshot.Grant.Name, snapshot.Query).Hits;
                return hits.Length == 1 && hits[0].Stamp == snapshot.Stamp;
            }
            catch (Exception) { return false; }
        }
    }
}
#endif
