#if IMHELPER_APP
using IMHelper.Moments;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void RegisterMoments()
        {
            Pages.Add("朋友圈", scope => new MomentsPanel(scope.Account, scope.Contact, scope.Group,
                scope.Synthetic, scope.Stop, Gate));
        }
    }
}
#endif
