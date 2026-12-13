#if IMHELPER_APP
using IMHelper.Moments;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void RegisterMoments()
        {
            var observed = new System.WeakReference<DesktopTurn>(null);
            Observed += turn => observed.SetTarget(turn);
            Pages.Add("朋友圈", scope => {
                var panel = new MomentsPanel(scope.Account, scope.Contact, scope.Group,
                    scope.Synthetic, scope.Stop, Gate);
                panel.Attach(scope, observed);
                return panel;
            });
        }
    }
}
#endif
