#if IMHELPER_APP
using System;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        internal IWriteDriver WriteDriver { get; set; }
    }

    internal sealed class WriteContext
    {
        internal string VerifiedQuestion { get; set; }
        internal WriteContext Copy() { return (WriteContext)MemberwiseClone(); }
        internal Stamp Target { get; set; }
        internal Incoming Round { get; set; }
        internal bool IdentityVerified { get; set; }
        internal bool Authorized { get; set; }
        internal bool W3 { get; set; }
        internal bool W4 { get; set; }
        internal bool W7 { get; set; }
        internal bool DetectsIntervention { get; set; }
        internal bool Continuous { get; set; }
        internal Verification HostCheck { get; set; }
    }

    internal interface IWriteDriver
    {
        WriteContext Inspect(DesktopTurn turn);
        Verification Prepare(DesktopTurn turn, Guid intent, Preview preview, CancellationToken stop);
        Task<Echo> CommitAsync(DesktopTurn turn, Operation operation, CancellationToken stop);
        void Cancel(Guid intent);
    }

    internal interface IGuardedWriteDriver : IWriteDriver
    {
        IDisposable BindGuard(DesktopTurn turn, Guid intent, Func<bool> check);
    }

    internal interface IDecisionFeed
    {
        void Incoming(DesktopTurn turn, Func<bool> recheck, Action<string> status);
    }
}
#endif
