#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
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
                new LibraryPage(scope, new Knowledge(root, scope.Account, ContextBridge.Contact(scope)))));
            Pages.Add("外部检索", scope => knowledgeBridge.Open(scope, root =>
                new DifyPage(scope, new Dify(root, scope.Account, ContextBridge.Contact(scope)))));
            ContextSources.Add(knowledgeBridge.Supply);
        }

        partial void RegisterSkill()
        {
            Pages.Add("对话策略", scope => knowledgeBridge.Open(scope, root =>
                new SkillPage(scope, new Strategies(root, scope.Account, ContextBridge.Contact(scope)))));
        }

        internal bool RecheckKnowledge(DesktopTurn turn) { return knowledgeBridge.Current(turn); }
    }

    internal sealed class ContextBridge
    {
        sealed class Snapshot
        {
            internal readonly string Library, Skill, Stamp, Query;
            internal Snapshot(string library, string skill, string stamp, string query)
            {
                Library = library; Skill = skill; Stamp = stamp; Query = query;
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
            string library = knowledge.Bound();
            var skill = new Strategies(root, scope.Account, Contact(scope)).Resolve();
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
            used.Add(turn, new Snapshot(library, skill == null ? null : skill.Digest, stamp, query));
        }

        internal bool Current(DesktopTurn turn)
        {
            Snapshot snapshot;
            if (turn == null || !turn.Verified) return false;
            if (!used.TryGetValue(turn, out snapshot)) return true;
            try
            {
                var scope = turn.Scope;
                var skill = new Strategies(root, scope.Account, Contact(scope)).Resolve();
                if ((skill == null ? null : skill.Digest) != snapshot.Skill) return false;
                var knowledge = new Knowledge(root, scope.Account, Contact(scope));
                if (knowledge.Bound() != snapshot.Library) return false;
                if (snapshot.Library == null) return true;
                var hits = knowledge.Search(snapshot.Library, snapshot.Query).Hits;
                return hits.Length == 1 && hits[0].Stamp == snapshot.Stamp;
            }
            catch (Exception) { return false; }
        }
    }
}
#endif
