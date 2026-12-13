#if IMHELPER_APP
using System;
using System.IO;
using System.Windows.Forms;
using IMHelper.Learning;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        static Journal OpenLearning(LearningAccess.Session session)
        {
            session.Stop.Token.ThrowIfCancellationRequested();
            var owner = session.Scope;
            var journal = new Journal(LearningScope.LocalRoot(), Path.GetFullPath("logs"), owner) { Stop = session.Stop.Token };
            journal.Stop.ThrowIfCancellationRequested();
            if (journal.State.Version != null && !owner.Matches(journal.State.Owner)) throw new InvalidDataException();
            return journal;
        }

        partial void RegisterTraining()
        {
            Pages.Add("学习与训练", scope => {
                if (scope.Group) return new Label { Text = "仅支持已获授权的普通私聊。" };
                if (scope.Synthetic) return new TrainingPage(scope.Account, scope.Contact, true, scope.Stop, null, null);
                string plugin = scope.VerifiedPlugin;
                if (!scope.CanAccess(plugin)) return new Label { AutoSize = true, Text = "当前私聊未核验或已撤销，不可访问学习资料。" };
                var session = LearningSessions.Open(new LearningScope(plugin, scope.Account, scope.Contact, false), scope.Stop, scope.PrivacyToken(plugin));
                try
                {
                    return new TrainingPage(scope.Account, scope.Contact, false, session.Stop.Token, () => OpenLearning(session),
                        () => InvalidateContext(scope), session, () => scope.VerifiedPlugin == plugin && scope.CanAccess(plugin));
                }
                catch { session.Dispose(); throw; }
            });
            ContextSources.Add((turn, context) => {
                if (!turn.Verified || turn.Scope.Group || turn.Scope.Synthetic) return;
                var proof = turn.Identity;
                var owner = new LearningScope(proof.Plugin, proof.Account, proof.Contact, false);
                using (var session = LearningSessions.Open(owner, turn.Stop, turn.Scope.PrivacyToken(proof.Plugin)))
                    session.Run(() => {
                        var state = OpenLearning(session).State;
                        if (!turn.Verified || session.Stop.IsCancellationRequested) throw new OperationCanceledException();
                        if (!state.Revoked && state.Active == Workflow.Style) context.Style = state.Card;
                    });
            });
        }
    }
}
#endif
