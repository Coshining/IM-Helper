using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using IMHelper.App;
using Microsoft.Win32;

internal sealed class DailyObservation : IDisposable
{
    private readonly DesktopScope scope;
    private readonly DailyGrant grant;
    private readonly DailyChannel channel;
    private readonly Func<Target, Snapshot> readVisible;
    private readonly int owner = Thread.CurrentThread.ManagedThreadId;
    private readonly CancellationTokenSource stop;
    private readonly WindowLifetime lifetime;
    private CancellationTokenSource lease;
    private DailyPreview current;
    private Recognizer reader;
    private bool busy, disposed;

    internal static DailyObservation Open(DesktopScope scope, DailyGrant grant, DailyChannel channel,
        Func<Target, Snapshot> readVisible)
    {
        if (scope == null || scope.Synthetic || scope.AuthorizedWindow != IntPtr.Zero || scope.SelectedWindow != null ||
            scope.Contact == "文件传输助手" || !scope.Stop.CanBeCanceled || scope.Stop.IsCancellationRequested ||
            String.IsNullOrWhiteSpace(scope.Account) || String.IsNullOrWhiteSpace(scope.Contact) || grant == null ||
            (channel == DailyChannel.Uia) != (readVisible != null)) return null;
        DailyObservation result = null;
        try
        {
            var privacy = scope.PrivacyToken("weixin");
            if (!privacy.CanBeCanceled || privacy.IsCancellationRequested || !grant.Allows(channel) ||
                scope.Stop.IsCancellationRequested || privacy.IsCancellationRequested ||
                !WindowLifetime.SameProcess(grant.Target)) return null;
            result = new DailyObservation(scope, grant, channel, readVisible, privacy);
            if (result.Allowed()) return result;
        }
        catch (Exception) { }
        if (result != null) result.Dispose();
        return null;
    }

    private DailyObservation(DesktopScope scope, DailyGrant grant, DailyChannel channel,
        Func<Target, Snapshot> readVisible, CancellationToken privacy)
    {
        this.scope = scope;
        this.grant = grant;
        this.channel = channel;
        this.readVisible = readVisible;
        stop = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop, privacy, grant.Lost);
        try
        {
            lifetime = new WindowLifetime(grant.Target, Retire);
            SystemEvents.SessionSwitch += SessionChanged;
        }
        catch
        {
            if (lifetime != null) lifetime.Dispose();
            stop.Dispose();
            throw;
        }
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs change) { Retire(); }

    private void Retire()
    {
        try { stop.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (AggregateException) { }
    }

    private bool Allowed()
    {
        if (disposed || stop.IsCancellationRequested) return false;
        if (lifetime.Active && scope.CanAccess("weixin") && grant.Allows(channel) &&
            !disposed && lifetime.Active && !stop.IsCancellationRequested) return true;
        Retire();
        return false;
    }

    private bool CheckTarget(Rectangle area, int dpi)
    {
        var target = grant.Target;
        if (!Allowed() || Desktop.GetForegroundWindow() != target.Handle) return false;
        var observed = new Weixin(target, false).Resolve();
        return observed != null && observed.Kind == target.Kind && observed.Pid == target.Pid &&
            observed.ThreadId == target.ThreadId && observed.ProcessStart == target.ProcessStart &&
            observed.Caption == target.Caption && Allowed() && Desktop.Clear(target, area) &&
            Desktop.GetDpiForWindow(target.Handle) == dpi && Desktop.GetForegroundWindow() == target.Handle &&
            !stop.IsCancellationRequested;
    }

    private Snapshot Sample(Rectangle area, int dpi)
    {
        if (channel == DailyChannel.Uia) return readVisible(grant.Target);
        using (var image = Desktop.Capture(grant.Target, area))
        {
            if (image == null || !CheckTarget(area, dpi)) return null;
            if (reader == null) reader = new Recognizer();
            if (!Allowed()) return null;
            return reader.Read(grant.Target.Kind, dpi, Recognizer.Encode(image));
        }
    }

    private static bool Same(Snapshot left, Snapshot right)
    {
        return left != null && right != null && left.Title == right.Title && right.Rows != null &&
            left.Rows.SequenceEqual(right.Rows);
    }

    private bool Refresh(bool discoverOnly)
    {
        if (busy || disposed || Thread.CurrentThread.ManagedThreadId != owner) return false;
        busy = true;
        bool valid = false;
        try
        {
            if (!Allowed()) return false;
            var target = grant.Target;
            var area = Desktop.Bounds(target.Handle);
            int dpi = Desktop.GetDpiForWindow(target.Handle);
            if (area.IsEmpty || dpi <= 0 || !CheckTarget(area, dpi)) return false;
            if (discoverOnly) return valid = true;
            var frame = Sample(area, dpi);
            if (!Allowed() || frame == null || String.IsNullOrWhiteSpace(frame.Title) || frame.Rows == null ||
                frame.Rows.Any(row => row == null || String.IsNullOrWhiteSpace(row.Text)) ||
                (target.Kind == Kind.Chat && frame.Title != target.Caption)) return false;
            var snapshot = new Snapshot(frame.Title, (Bubble[])frame.Rows.Clone());
            if (!CheckTarget(area, dpi)) return false;
            var confirmation = Sample(area, dpi);
            if (!Allowed() || !Same(snapshot, confirmation) || !CheckTarget(area, dpi)) return false;
            if (current == null || !Same(snapshot, current.View))
            {
                Invalidate();
                if (!Allowed()) return false;
                lease = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, grant.Lost);
                current = new DailyPreview(grant, channel, snapshot, lease.Token);
            }
            return valid = !current.Revoked.IsCancellationRequested;
        }
        catch (Exception) { Retire(); return false; }
        finally
        {
            if (!valid) Invalidate();
            busy = false;
        }
    }

    internal Target Discover() { return Refresh(true) ? grant.Target : null; }
    internal DailyPreview Read() { return Refresh(false) ? current : null; }
    internal bool Recheck(DailyPreview preview)
    {
        return preview != null && preview == current && !preview.Revoked.IsCancellationRequested && Read() == preview;
    }

    private void Invalidate()
    {
        var previous = lease;
        lease = null;
        current = null;
        if (previous == null) return;
        try { previous.Cancel(); }
        catch (AggregateException) { }
        finally { previous.Dispose(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        if (Thread.CurrentThread.ManagedThreadId != owner) { Retire(); return; }
        disposed = true;
        SystemEvents.SessionSwitch -= SessionChanged;
        Retire();
        Invalidate();
        lifetime.Dispose();
        stop.Dispose();
        if (reader != null) reader.Dispose();
    }
}
