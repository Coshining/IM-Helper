#if IMHELPER_APP
using System.Threading.Tasks;

namespace IMHelper.App
{
    internal interface IManagedReplies
    {
        Task<Suggestions> GenerateManagedAsync(DesktopTurn turn);
    }
}
#endif
