using System;
using System.Collections.Generic;
using System.Linq;

namespace IMHelper.Memory
{
    public sealed class ConversationContext
    {
        public readonly Guid Revision;
        public readonly bool HasGap;
        public readonly Message[] Turn, Recent;
        public readonly MemoryItem[] Issues, Relevant;
        public readonly string Summary;
        public readonly Guid[] SummarySources;

        internal ConversationContext(Archive data, string query)
        {
            Revision = data.Revision;
            HasGap = data.HasGap;
            var rows = data.Rows.Where(row => row.Active).ToArray();
            Recent = rows.Skip(Math.Max(0, rows.Length - 20)).Select(row => row.Copy()).ToArray();
            var last = data.Rows.LastOrDefault();
            Turn = data.Rows.AsEnumerable().Reverse().TakeWhile(row => row.Active && row.Direction == Direction.Peer &&
                row.Speaker == last.Speaker).Reverse().Select(row => row.Copy()).ToArray();
            var conflicts = data.Conflicts();
            var usable = data.Items.Where(item => !item.Disabled && !item.Resolved && !conflicts.Contains(item.Id) &&
                (data.Kind != ChatKind.Group || (item.Kind != MemoryKind.Note && Turn.Length != 0 && item.Speaker == last.Speaker)));
            Issues = usable.Where(item => item.Kind == MemoryKind.OpenIssue).Select(item => item.Copy()).ToArray();
            string search = query ?? String.Join(" ", Turn.Select(row => row.Text));
            Relevant = usable.Where(item => item.Kind != MemoryKind.OpenIssue)
                .Select(item => new { Item = item, Score = Rank(item, search) }).Where(match => match.Score > 0)
                .OrderByDescending(match => match.Item.Review == Review.Locked).ThenByDescending(match => match.Score)
                .ThenByDescending(match => match.Item.Verified).Take(5).Select(match => match.Item.Copy()).ToArray();
            int boundary = rows.Length / 30 * 30;
            var block = rows.Take(boundary).Skip(Math.Max(0, boundary - 30)).ToArray();
            var excerpts = block.GroupBy(row => new { row.Direction, row.Speaker }).SelectMany(group =>
                new[] { group.First(), group.Last() }).Distinct().OrderBy(row => Array.IndexOf(block, row)).ToArray();
            SummarySources = excerpts.Select(row => row.Id).ToArray();
            Summary = String.Join("\n", excerpts.Select(row => row.Direction + ": " + Shorten(row.Text)));
        }

        static string Shorten(string text)
        {
            if (text.Length <= 80) return text;
            return text.Substring(0, Char.IsHighSurrogate(text[79]) ? 79 : 80) + "…";
        }

        static int Rank(MemoryItem item, string query)
        {
            if (String.IsNullOrWhiteSpace(query)) return 1;
            string value = item.Topic + " " + item.Content;
            if (value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                query.IndexOf(item.Topic, StringComparison.OrdinalIgnoreCase) >= 0) return 100;
            var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 1; index < query.Length; index++)
                if (!Char.IsWhiteSpace(query[index - 1]) && !Char.IsWhiteSpace(query[index]))
                    words.Add(query.Substring(index - 1, 2));
            return words.Count(word => value.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    public sealed partial class MemoryService
    {
        public ConversationContext Context(Binding binding, string query = null)
        {
            lock (gate) return new ConversationContext(Load(binding), query);
        }
    }
}
