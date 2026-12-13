using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace IMHelper.Memory
{
    public enum Capture { Baseline, Live, Resume, History, Import, Echo }
    public enum Direction { Unknown, Peer, Own, System }
    public enum MessageKind { Text, Image, Voice, File, Other }
    public enum Precision { Unknown, Day, Minute, Second, Exact }
    public enum SourceState { Active, Corrected, Recalled, Deleted }

    public sealed class Observation
    {
        public readonly Direction Direction;
        public readonly string Text, Speaker, NativeId;
        public readonly MessageKind Kind;
        public readonly DateTimeOffset? Time;
        public readonly Precision Precision;
        internal readonly string Digest;
        internal long SourcePosition { get; private set; }

        internal void MarkTail(long position)
        {
            if (position > 0) SourcePosition = position;
        }

        public Observation(Direction direction, string text, string speaker = null, string nativeId = null,
            MessageKind kind = MessageKind.Text, DateTimeOffset? time = null, Precision precision = Precision.Exact)
        {
            Direction = Require.Valid(direction);
            Kind = Require.Valid(kind);
            Text = Require.Text(text);
            Speaker = speaker == null ? null : Require.Text(speaker);
            NativeId = nativeId == null ? null : Require.Text(nativeId);
            Time = time;
            Precision = time.HasValue ? Require.Valid(precision) : Precision.Unknown;
            Digest = Fingerprint(text);
        }

        internal static string Fingerprint(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim().Normalize();
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(normalized)));
        }

        internal static long Start(DateTimeOffset value, Precision precision)
        {
            long unit = Unit(precision);
            return value.UtcTicks - value.Ticks % unit;
        }

        internal static long Unit(Precision precision)
        {
            switch (precision)
            {
                case Precision.Day: return TimeSpan.TicksPerDay;
                case Precision.Minute: return TimeSpan.TicksPerMinute;
                case Precision.Second: return TimeSpan.TicksPerSecond;
                default: return 1;
            }
        }
    }

    [DataContract]
    public sealed class Message
    {
        [DataMember] public Guid Id { get; private set; }
        [DataMember] public long Sequence { get; private set; }
        [DataMember] public long SourcePosition { get; private set; }
        [DataMember] public Capture Origin { get; private set; }
        [DataMember] public Direction Direction { get; private set; }
        [DataMember] public MessageKind Kind { get; private set; }
        [DataMember] public DateTimeOffset? Time { get; private set; }
        [DataMember] public Precision Precision { get; private set; }
        [DataMember] public DateTimeOffset Expires { get; private set; }
        [DataMember] public string Text { get; private set; }
        [DataMember] public string Speaker { get; private set; }
        [DataMember] public string NativeId { get; private set; }
        [DataMember] public SourceState State { get; private set; }
        [DataMember] string digest, correctedDigest;
        public bool Active { get { return Text != null; } }

        internal Message(Observation row, Capture capture, long sequence, DateTimeOffset now)
        {
            Id = Guid.NewGuid();
            Sequence = sequence;
            SourcePosition = row.SourcePosition;
            Origin = capture;
            Direction = row.Direction;
            Kind = row.Kind;
            Time = row.Time;
            Precision = row.Precision;
            Expires = (row.Time < now ? row.Time.Value : now).AddDays(30);
            Text = row.Text;
            Speaker = row.Speaker;
            NativeId = row.NativeId;
            digest = row.Digest;
        }

        internal bool Matches(Observation row)
        {
            if (NativeId != null && row.NativeId != null) return NativeId == row.NativeId;
            if (Direction != row.Direction || Kind != row.Kind || Speaker != row.Speaker) return false;
            if (!HasText(row)) return false;
            if (Precision == Precision.Unknown || row.Precision == Precision.Unknown) return true;
            long left = Observation.Start(Time.Value, Precision), right = Observation.Start(row.Time.Value, row.Precision);
            return left < right + Observation.Unit(row.Precision) && right < left + Observation.Unit(Precision);
        }

        internal bool HasText(Observation row) { return digest == row.Digest || correctedDigest == row.Digest; }

        internal void Change(SourceState state, string replacement)
        {
            if (replacement != null)
            {
                correctedDigest = Observation.Fingerprint(replacement);
                Id = Guid.NewGuid();
            }
            State = state;
            Text = replacement;
        }

        internal Message Copy() { return (Message)MemberwiseClone(); }
    }

    public sealed class HistoryView
    {
        public readonly Guid Revision;
        public readonly bool HasGap;
        public readonly Message[] Messages;
        public readonly DateTimeOffset? From, To;

        internal HistoryView(Archive data)
        {
            Revision = data.Revision;
            HasGap = data.HasGap;
            Messages = data.Rows.Where(row => row.Active).Select(row => row.Copy()).ToArray();
            From = Messages.Min(row => row.Time);
            To = Messages.Max(row => row.Time);
        }
    }

    public sealed class MergeResult
    {
        public readonly int Added;
        public readonly bool HasGap;
        public readonly Guid Revision;
        public readonly Guid[] NewIncoming;

        internal MergeResult(Archive data, int added, Guid[] incoming)
        {
            Revision = data.Revision;
            HasGap = data.HasGap;
            Added = added;
            NewIncoming = incoming;
        }
    }

    internal sealed partial class Archive
    {
        [DataMember] internal List<Message> Rows = new List<Message>();
        [DataMember] internal bool HasGap;
        [DataMember] internal long Sequence;
        [DataMember] long baselinePosition, baselineSequence;

        internal long TailPosition
        {
            get
            {
                if (Rows.Count == 0) return 0;
                var tail = Rows[Rows.Count - 1];
                return tail.Sequence == baselineSequence ? baselinePosition : tail.SourcePosition;
            }
        }

        internal bool RecordBaseline(long position)
        {
            if (Rows.Count == 0 || position <= TailPosition) return false;
            baselineSequence = Rows[Rows.Count - 1].Sequence;
            baselinePosition = position;
            return true;
        }

        internal bool Purge(DateTimeOffset now)
        {
            int removed = Rows.RemoveAll(row => row.Expires <= now);
            removed += Items.RemoveAll(item => item.Expires <= now);
            return removed > 0;
        }

        internal int? Locate(Observation[] page, bool older)
        {
            if (!older && Rows.Count > 0 && page.Length > 0)
            {
                long previous = TailPosition;
                long latest = page[page.Length - 1].SourcePosition;
                if (previous > 0 && latest > 0)
                {
                    long distance = latest - previous;
                    if (distance < 0 || distance > page.Length) return null;
                    int aligned = Rows.Count - page.Length + (int)distance;
                    for (int index = Math.Max(0, -aligned); index < page.Length - distance; index++)
                        if (!Rows[aligned + index].Matches(page[index])) return null;
                    return aligned;
                }
            }
            int best = 0;
            int? offset = null;
            for (int step = 0; step < Rows.Count + page.Length - 1; step++)
            {
                int start = older ? 1 - page.Length + step : Rows.Count - 1 - step;
                int first = Math.Max(0, -start), end = Math.Min(page.Length, Rows.Count - start);
                if (end - first <= best) continue;
                int index = first;
                while (index < end && Rows[start + index].Matches(page[index])) index++;
                if (index != end) continue;
                best = end - first;
                offset = start;
                if (best == Math.Min(page.Length, Rows.Count)) break;
            }
            return offset;
        }
    }
}
