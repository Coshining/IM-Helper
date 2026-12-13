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
    internal Snapshot Current { get; private set; }
    internal int Added { get; private set; }
    internal int Generation { get; private set; }
    internal bool Baseline { get; private set; }
    internal DateTime Updated { get; private set; }

    internal void Reset()
    {
        Current = null;
        Added = 0;
        Generation++;
    }

    internal bool Accept(int generation, Snapshot next)
    {
        if (generation != Generation) return false;
        if (next == null || String.IsNullOrWhiteSpace(next.Title)) { Reset(); return false; }
        if (Current != null && Current.Title != next.Title) Reset();
        Baseline = Current == null;
        Added = 0;
        if (!Baseline)
        {
            var previous = Current.Rows;
            int overlap = Math.Min(previous.Length, next.Rows.Length);
            while (overlap > 0 && !previous.Skip(previous.Length - overlap).SequenceEqual(next.Rows.Take(overlap)))
                overlap--;
            if (previous.Length > 0 && overlap == 0) Baseline = true;
            else Added = next.Rows.Length - overlap;
        }
        Current = next;
        Updated = DateTime.Now;
        return true;
    }
}
