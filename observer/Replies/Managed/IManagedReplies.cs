#if IMHELPER_APP
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal interface IManagedReplies
    {
        Task<Suggestions> GenerateManagedAsync(DesktopTurn turn);
    }

    internal interface IManagedReplyConsent
    {
        Task<bool> AuthorizeManagedAsync(DesktopTurn turn, IWin32Window owner);
        bool IsManagedCurrent(DesktopTurn turn);
        void RevokeManaged();
    }
}
#endif
