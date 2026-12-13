using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

internal interface IObservationBinding
{
    bool Revoked { get; }
    bool IsCurrent(Target target, int generation, Snapshot snapshot);
}

internal sealed class Watch : IDisposable
{
    internal readonly Target Target;
    private readonly Timeline timeline;
    private readonly Sidebar panel;
    private readonly bool demo;
    private readonly WindowLifetime lifetime;
    private readonly IObservationBinding binding;
    private Recognizer reader;
    private Task<Snapshot> pending;
    private byte[] last;
    private int generation;
    private DateTime next;
    private bool visibleFrame;
    private Rectangle sampledArea;
    private int sampledDpi;
    private bool hadSlot;
    private bool wasForeground;
    private bool disposed;
    private bool validating;
    private int sessionEpoch;
    private int acceptedEpoch;
    private volatile bool locked;
    private bool ValidSession { get { return !disposed && !locked && Volatile.Read(ref sessionEpoch) == acceptedEpoch && (demo || lifetime.Active); } }
    internal Snapshot Preview { get { return visibleFrame && ValidSession ? timeline.Current : null; } }
    internal int Added { get { return Preview == null ? 0 : timeline.Added; } }
    internal Rectangle PanelArea { get { return panel.Visible ? Desktop.Bounds(panel.Handle) : Rectangle.Empty; } }
    internal int Scans { get; private set; }
    internal int Generation { get { return timeline.Generation; } }
    internal int Interruptions { get; private set; }
    internal string TestStatus { get; set; }
    private string status = "等待画面";

    internal Watch(Target target, bool demo, IObservationBinding binding = null)
    {
        Target = target;
        this.demo = demo;
        timeline = demo ? Timeline.ForControlledSample() : new Timeline();
        this.binding = binding;
        if (!demo) lifetime = new WindowLifetime(target);
        panel = new Sidebar(timeline, demo ? "模拟数据" : "本机 OCR");
        SystemEvents.SessionSwitch += SessionChanged;
    }

    internal bool CanReuse(Target current)
    {
        return !disposed && current != null && current.Handle == Target.Handle && current.Pid == Target.Pid &&
            current.Kind == Target.Kind && current.Caption == Target.Caption && current.ThreadId == Target.ThreadId &&
            current.ProcessStart == Target.ProcessStart && (demo || lifetime.Active);
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs change)
    {
        locked = change.Reason != SessionSwitchReason.SessionUnlock &&
            change.Reason != SessionSwitchReason.ConsoleConnect;
        Interlocked.Increment(ref sessionEpoch);
    }

    internal void Interrupt()
    {
        Interruptions++;
        panel.Hide();
        if (last != null || timeline.Current != null) timeline.Reset();
        visibleFrame = false;
        last = null;
        TestStatus = null;
        next = DateTime.MinValue;
    }

    internal bool Revalidate(int expectedGeneration, Snapshot expected)
    {
        return Validate(expectedGeneration, expected, true);
    }

    internal bool RevalidatePreview(int expectedGeneration, Snapshot expected)
    {
        return Validate(expectedGeneration, expected, false);
    }

    private bool Validate(int expectedGeneration, Snapshot expected, bool requireBinding)
    {
        if (expected == null || !ReferenceEquals(expected, Preview) || expectedGeneration != Generation ||
            demo || !panel.Visible || pending != null || validating || panel.InvokeRequired) return false;
        validating = true;
        try
        {
            var source = new Weixin(Target);
            var proof = requireBinding ? binding : null;
            if (CheckFrame(source, expectedGeneration, expected) &&
                (proof == null || (!proof.Revoked && proof.IsCurrent(Target, expectedGeneration, expected))) &&
                CheckFrame(source, expectedGeneration, expected) &&
                (proof == null || ConfirmBinding(source, proof, expectedGeneration, expected)))
                return !requireBinding || proof != null;
        }
        catch (System.ComponentModel.Win32Exception) { }
        catch (InvalidOperationException) { }
        finally { validating = false; }
        if (!disposed) Interrupt();
        return false;
    }

    private bool ConfirmBinding(Weixin source, IObservationBinding proof, int expectedGeneration, Snapshot expected)
    {
        return CanReuse(source.Resolve()) && StillBound(expectedGeneration, expected) &&
            !proof.Revoked && proof.IsCurrent(Target, expectedGeneration, expected) &&
            StillBound(expectedGeneration, expected) && !proof.Revoked &&
            CheckFrame(new Weixin(Target, false), expectedGeneration, expected) && !proof.Revoked;
    }

    private bool CheckFrame(Weixin source, int expectedGeneration, Snapshot expected)
    {
        if (Desktop.GetForegroundWindow() != Target.Handle || !CanReuse(source.Resolve()) ||
            !StillBound(expectedGeneration, expected)) return false;
        using (var fresh = Desktop.Capture(Target, sampledArea))
        {
            return fresh != null && last != null && Recognizer.Encode(fresh).SequenceEqual(last) &&
                StillBound(expectedGeneration, expected);
        }
    }

    private bool StillBound(int expectedGeneration, Snapshot expected)
    {
        return ValidSession && Desktop.GetDpiForWindow(Target.Handle) == sampledDpi &&
            Desktop.Clear(Target, sampledArea) && Desktop.GetForegroundWindow() == Target.Handle &&
            panel.Visible && pending == null &&
            ReferenceEquals(Preview, expected) && Generation == expectedGeneration;
    }

    private Snapshot Analyze(int dpi, byte[] bytes)
    {
        if (reader == null) reader = new Recognizer();
        return reader.Read(Target.Kind, dpi, bytes);
    }

    private void Observe(byte[] bytes, int dpi)
    {
        bool unchanged = last != null && bytes.SequenceEqual(last);
        if (!unchanged) { visibleFrame = false; panel.Hide(); }
        if (pending != null)
        {
            if (!pending.IsCompleted)
            {
                if (!unchanged) last = null;
                return;
            }
            var completed = pending;
            pending = null;
            if (completed.IsFaulted || completed.IsCanceled)
            {
                Audit.Write("recognition_failed type=" + (completed.IsCanceled ? "Canceled" : completed.Exception.GetBaseException().GetType().Name));
                if (reader != null) reader.Dispose();
                reader = null;
                Interrupt();
                next = DateTime.UtcNow.AddSeconds(4);
                return;
            }
            if (unchanged && generation == timeline.Generation && ValidSession)
            {
                var view = completed.Result;
                bool matches = Target.Kind == Kind.Main || view.Title == Target.Caption;
                if (!matches || !timeline.Accept(generation, view))
                {
                    Interrupt();
                    next = DateTime.UtcNow.AddSeconds(1);
                    return;
                }
                visibleFrame = true;
                status = "仅预览";
                if (demo) Audit.Write("demo frame accepted added=" + timeline.Added);
            }
        }
        if (unchanged && visibleFrame) return;
        last = bytes;
        generation = timeline.Generation;
        pending = Task.Run(() => Analyze(dpi, bytes));
    }

    internal void Tick(Rectangle area, Rectangle slot, Bitmap simulation)
    {
        if (disposed) return;
        int dpi = Desktop.GetDpiForWindow(Target.Handle);
        int epoch = Volatile.Read(ref sessionEpoch);
        bool foreground = !demo && Desktop.GetForegroundWindow() == Target.Handle;
        bool lostFocus = wasForeground && !foreground;
        bool gainedFocus = !wasForeground && foreground;
        wasForeground = foreground;
        if (lostFocus || epoch != acceptedEpoch || hadSlot != !slot.IsEmpty || area != sampledArea || dpi != sampledDpi)
        {
            Interrupt();
            acceptedEpoch = epoch;
            sampledArea = area;
            sampledDpi = dpi;
            hadSlot = !slot.IsEmpty;
        }
        if (!ValidSession || area.IsEmpty || dpi <= 0 || Target.Kind == Kind.Unknown || (!demo && !Desktop.Clear(Target, area)))
        {
            Interrupt();
            return;
        }
        bool checkMain = visibleFrame && hadSlot && Target.Kind == Kind.Main && foreground;
        if (gainedFocus || checkMain || DateTime.UtcNow >= next)
        {
            next = DateTime.UtcNow.AddMilliseconds(380);
            using (var image = demo ? null : Desktop.Capture(Target, area))
            {
                var frame = demo ? simulation : image;
                if (frame == null || !ValidSession || (foreground && Desktop.GetForegroundWindow() != Target.Handle))
                {
                    Interrupt();
                    return;
                }
                Observe(Recognizer.Encode(frame), demo ? 96 : dpi);
                Scans++;
            }
        }
        if (Preview != null) panel.Display(slot, dpi, TestStatus ?? status);
        else panel.Hide();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        SystemEvents.SessionSwitch -= SessionChanged;
        if (lifetime != null) lifetime.Dispose();
        Interrupt();
        panel.Dispose();
        if (pending != null && !pending.IsCompleted)
            Task.WaitAny(new Task[] { pending }, 3000);
        if (reader != null) reader.Dispose();
    }
}
