using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class Watch : IDisposable
{
    internal readonly Target Target;
    private readonly Timeline timeline = new Timeline();
    private readonly Sidebar panel;
    private readonly bool demo;
    private Recognizer reader;
    private Task<Snapshot> pending;
    private byte[] last;
    private int generation;
    private DateTime next;
    private bool visibleFrame;
    internal Snapshot Preview { get { return visibleFrame ? timeline.Current : null; } }
    internal int Added { get { return timeline.Added; } }
    internal Rectangle PanelArea { get { return panel.Visible ? Desktop.Bounds(panel.Handle) : Rectangle.Empty; } }
    internal int Scans { get; private set; }
    internal int Generation { get { return timeline.Generation; } }
    internal string TestStatus { get; set; }
    private string status = "等待画面";

    internal Watch(Target target, bool demo)
    {
        Target = target;
        this.demo = demo;
        panel = new Sidebar(timeline, demo ? "模拟数据" : "本机 OCR");
    }

    internal void Interrupt()
    {
        panel.Hide();
        if (last != null || visibleFrame) timeline.Reset();
        visibleFrame = false;
        last = null;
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
            if (!pending.IsCompleted) return;
            var completed = pending;
            pending = null;
            if (completed.IsFaulted)
            {
                Audit.Write("recognition_failed type=" + completed.Exception.GetBaseException().GetType().Name);
                if (reader != null) reader.Dispose();
                reader = null;
                Interrupt();
                next = DateTime.UtcNow.AddSeconds(4);
                return;
            }
            if (unchanged && generation == timeline.Generation)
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
        int dpi = Desktop.GetDpiForWindow(Target.Handle);
        if (area.IsEmpty || dpi <= 0 || (!demo && !Desktop.Clear(Target, area)))
        {
            Interrupt();
            return;
        }
        if (DateTime.UtcNow >= next)
        {
            next = DateTime.UtcNow.AddMilliseconds(380);
            using (var image = demo ? null : Desktop.Capture(Target, area))
            {
                var frame = simulation ?? image;
                if (frame == null) { Interrupt(); return; }
                Observe(Recognizer.Encode(frame), demo ? 96 : dpi);
                Scans++;
            }
        }
        if (visibleFrame) panel.Display(slot, dpi, TestStatus ?? status);
        else panel.Hide();
    }

    public void Dispose()
    {
        Interrupt();
        panel.Dispose();
        if (pending != null && !pending.IsCompleted)
            Task.WaitAny(new Task[] { pending }, 3000);
        if (reader != null) reader.Dispose();
    }
}
