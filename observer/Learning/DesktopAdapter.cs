#if IMHELPER_APP
using System;
using System.IO;
using System.Windows.Forms;
using IMHelper.Learning;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        static Journal OpenLearning(DesktopScope scope)
        {
            if (scope.Synthetic || scope.Group || scope.Stop.IsCancellationRequested) throw new OperationCanceledException();
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(root)) throw new IOException();
            return new Journal(Path.Combine(root, "IM-Helper", "Learning"), Path.GetFullPath("logs"), scope.Account, scope.Contact);
        }

        partial void RegisterTraining()
        {
            Pages.Add("学习与训练", scope => {
                if (scope.Group) return new Label { Text = "仅支持已获授权的普通私聊。" };
                return new TrainingPage(scope.Account, scope.Contact, scope.Synthetic, scope.Stop, () => OpenLearning(scope),
                    () => { if (Actions != null) Actions.Pause(); });
            });
            ContextSources.Add((turn, context) => {
                if (!turn.Verified || turn.Scope.Group || turn.Scope.Synthetic) return;
                var state = OpenLearning(turn.Scope).State;
                if (!state.Revoked && state.Active == Workflow.Style) context.Style = state.Card;
            });
        }
    }
}
#endif
