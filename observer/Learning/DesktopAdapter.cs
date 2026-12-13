#if IMHELPER_APP
using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using IMHelper.Learning;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        readonly ConditionalWeakTable<DesktopScope, VerifiedIdentity> learningBindings = new ConditionalWeakTable<DesktopScope, VerifiedIdentity>();

        Journal OpenLearning(DesktopScope scope)
        {
            if (scope.Synthetic || scope.Group || scope.Stop.IsCancellationRequested) throw new OperationCanceledException();
            VerifiedIdentity proof;
            if (!learningBindings.TryGetValue(scope, out proof) || !proof.Valid(scope))
                throw new InvalidOperationException("需要当前插件核验私聊归属，未核验只能本机预览。");
            return OpenLearning(scope, proof);
        }

        static Journal OpenLearning(DesktopScope scope, VerifiedIdentity proof)
        {
            var owner = new LearningScope(proof.Plugin, proof.Account, proof.Contact, false);
            var journal = new Journal(LearningScope.LocalRoot(), Path.GetFullPath("logs"), owner);
            if (journal.State.Version != null && !owner.Matches(journal.State.Owner)) throw new InvalidDataException();
            return journal;
        }

        partial void RegisterTraining()
        {
            Observed += turn => {
                if (!turn.Verified || turn.Scope.Group || turn.Scope.Synthetic) return;
                learningBindings.Remove(turn.Scope);
                learningBindings.Add(turn.Scope, turn.Identity);
            };
            Pages.Add("学习与训练", scope => {
                if (scope.Group) return new Label { Text = "仅支持已获授权的普通私聊。" };
                return new TrainingPage(scope.Account, scope.Contact, scope.Synthetic, scope.Stop, () => OpenLearning(scope),
                    () => InvalidateContext(scope));
            });
            ContextSources.Add((turn, context) => {
                if (!turn.Verified || turn.Scope.Group || turn.Scope.Synthetic) return;
                var state = OpenLearning(turn.Scope, turn.Identity).State;
                if (!state.Revoked && state.Active == Workflow.Style) context.Style = state.Card;
            });
        }
    }
}
#endif
