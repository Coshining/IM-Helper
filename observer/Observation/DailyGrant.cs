using System;
using System.Threading;

internal enum DailyChannel { Uia, Ocr }

internal sealed class DailyGrant
{
    internal readonly Target Target;
    internal readonly long Generation;
    internal readonly CancellationToken Lost;
    private readonly Func<Target, long, bool> isCurrent;
    private readonly Func<bool> allowUia, allowOcr;

    internal DailyGrant(Target target, long generation, CancellationToken lost,
        Func<Target, long, bool> isCurrent, Func<bool> allowUia, Func<bool> allowOcr)
    {
        Target = target;
        Generation = generation;
        Lost = lost;
        this.isCurrent = isCurrent;
        this.allowUia = allowUia;
        this.allowOcr = allowOcr;
    }

    internal bool Allows(DailyChannel channel)
    {
        return Target != null && Target.Handle != IntPtr.Zero && Target.Pid > 0 && Target.ThreadId > 0 &&
            Target.ProcessStart > 0 && (Target.Kind == Kind.Chat || Target.Kind == Kind.Main) &&
            !Target.IsAssistant && Generation > 0 && Lost.CanBeCanceled && !Lost.IsCancellationRequested &&
            isCurrent != null && allowUia != null && allowUia() &&
            (channel == DailyChannel.Uia || (channel == DailyChannel.Ocr && allowOcr != null && allowOcr())) &&
            !Lost.IsCancellationRequested && isCurrent(Target, Generation) && !Lost.IsCancellationRequested;
    }
}

internal sealed class DailyPreview
{
    internal readonly Target Target;
    internal readonly long Generation;
    internal readonly CancellationToken Revoked;
    internal readonly DailyChannel Channel;
    private readonly Snapshot snapshot;

    internal DailyPreview(DailyGrant grant, DailyChannel channel, Snapshot visible, CancellationToken revoked)
    {
        Target = grant.Target;
        Generation = grant.Generation;
        Channel = channel;
        Revoked = revoked;
        snapshot = Copy(visible);
    }

    private static Snapshot Copy(Snapshot value) { return new Snapshot(value.Title, (Bubble[])value.Rows.Clone()); }
    internal Snapshot View { get { return Revoked.IsCancellationRequested ? null : Copy(snapshot); } }
}
