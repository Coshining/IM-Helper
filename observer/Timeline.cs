using System;
using System.Linq;

internal sealed class Bubble : IEquatable<Bubble>
{
    internal readonly bool Own;
    internal readonly string Text;
    internal Bubble(bool own, string text) { Own = own; Text = text; }
    public bool Equals(Bubble other) { return other != null && Own == other.Own && Text == other.Text; }
    public override bool Equals(object other) { return Equals(other as Bubble); }
    public override int GetHashCode() { return Text.GetHashCode() ^ Own.GetHashCode(); }
}

internal sealed class Snapshot
{
    internal readonly string Title;
    internal readonly Bubble[] Rows;
    internal Snapshot(string title, params Bubble[] rows) { Title = title; Rows = rows; }
}

internal sealed class Timeline
{
    private readonly bool controlledSample;
    private Bubble[] resumeAnchor;
    internal Snapshot Current { get; private set; }
    internal int Added { get; private set; }
    internal int Generation { get; private set; }
    internal bool Baseline { get; private set; }
    internal DateTime Updated { get; private set; }

    internal Timeline() { }
    private Timeline(bool controlledSample) { this.controlledSample = controlledSample; }
    internal static Timeline ForControlledSample() { return new Timeline(true); }

    internal void Reset()
    {
        Current = null;
        resumeAnchor = null;
        Added = 0;
        Baseline = true;
        Generation++;
    }

    private static int Overlap(Bubble[] previous, Bubble[] next)
    {
        int length = Math.Min(previous.Length, next.Length);
        while (length > 0 && !previous.Skip(previous.Length - length).SequenceEqual(next.Take(length)))
            length--;
        return length;
    }

    internal bool Accept(int generation, Snapshot next)
    {
        if (generation != Generation) return false;
        if (next == null || String.IsNullOrWhiteSpace(next.Title)) { Reset(); return false; }
        if (Current != null && (!controlledSample || Current.Title != next.Title)) Reset();
        Baseline = Current == null;
        Added = 0;
        if (!Baseline)
        {
            var previous = Current.Rows;
            int overlap = Overlap(previous, next.Rows);
            if (resumeAnchor != null)
            {
                Baseline = true;
                if (Overlap(resumeAnchor, next.Rows) > 0 ||
                    (next.Rows.Length > 0 && Overlap(next.Rows, resumeAnchor) == 0))
                    resumeAnchor = null;
            }
            else if (previous.Length > 0 && (overlap == 0 || next.Rows.Length < previous.Length))
            {
                Baseline = true;
                if (next.Rows.Length < previous.Length || Overlap(next.Rows, previous) > 0)
                    resumeAnchor = previous;
            }
            else Added = next.Rows.Length - overlap;
        }
        Current = next;
        Updated = DateTime.Now;
        return true;
    }
}
