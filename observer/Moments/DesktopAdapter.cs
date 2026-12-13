#if IMHELPER_APP
using System;
using System.Collections.Generic;
using IMHelper.Moments;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        readonly List<MomentsAccess> momentsAccess = new List<MomentsAccess>();
        internal Func<string, string, bool> MomentsAllowed = (account, contact) => true;

        internal void TrackMoments(MomentsPanel panel)
        {
            var grant = panel.Access;
            lock (momentsAccess) momentsAccess.Add(grant);
            panel.Disposed += delegate { lock (momentsAccess) momentsAccess.Remove(grant); };
        }

        partial void RegisterMoments()
        {
            var observed = new System.WeakReference<DesktopTurn>(null);
            Observed += turn => observed.SetTarget(turn);
            Pages.Add("朋友圈", scope => {
                if (!scope.Synthetic && (!scope.CanAccess("weixin") || !MomentsAllowed(scope.Account, null)))
                    return Ui.Label("此账号的朋友圈访问已撤销", 460);
                var panel = new MomentsPanel(scope.Account, scope.Contact, scope.Group,
                    scope.Synthetic, scope.Stop, Gate, scope);
                TrackMoments(panel);
                if (!scope.Synthetic && (!scope.CanAccess("weixin") || !MomentsAllowed(scope.Account, null)))
                {
                    panel.Dispose();
                    return Ui.Label("此账号的朋友圈访问已撤销", 460);
                }
                panel.Attach(scope, observed, () => MomentsAllowed(scope.Account, scope.Contact));
                return panel;
            });
        }
    }
}
#endif
