using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace IMHelper.Memory
{
    public enum MemoryKind { Fact, Inference, Note, OpenIssue }
    public enum Review { Unconfirmed, Confirmed, Locked }

    [DataContract]
    public sealed class MemoryItem
    {
        [DataMember] public Guid Id { get; private set; }
        [DataMember] public MemoryKind Kind { get; private set; }
        [DataMember] public string Topic { get; private set; }
        [DataMember] public string Content { get; internal set; }
        [DataMember] public string Speaker { get; private set; }
        [DataMember] public DateTimeOffset Verified { get; internal set; }
        [DataMember] public DateTimeOffset? Expires { get; internal set; }
        [DataMember] public Review Review { get; internal set; }
        [DataMember] public bool Disabled { get; internal set; }
        [DataMember] public bool Resolved { get; internal set; }
        [DataMember] internal Guid[] Sources;
        public Guid[] Evidence { get { return Sources.ToArray(); } }

        internal MemoryItem(MemoryKind kind, string topic, string content, Message[] evidence,
                            string speaker, DateTimeOffset now, DateTimeOffset? expires)
        {
            Id = Guid.NewGuid();
            Kind = Require.Valid(kind);
            Topic = Require.Text(topic).Trim();
            Content = Require.Text(content);
            Sources = evidence.Select(source => source.Id).ToArray();
            Speaker = speaker;
            Verified = now;
            Review = kind == MemoryKind.Note ? Review.Confirmed : Review.Unconfirmed;
            if (expires <= now) throw new ArgumentOutOfRangeException("expires");
            if (kind == MemoryKind.Inference && !expires.HasValue) expires = now.AddDays(30);
            DateTimeOffset? limit = evidence.Select(source => (DateTimeOffset?)source.Expires).Min();
            Expires = !expires.HasValue || limit < expires ? limit : expires;
        }

        internal MemoryItem Copy() { return (MemoryItem)MemberwiseClone(); }
    }

    public sealed class ProfileEntry
    {
        public readonly MemoryItem Item;
        public readonly Message[] Quotes;
        public readonly bool Conflicting;

        internal ProfileEntry(MemoryItem item, IDictionary<Guid, Message> sources, bool conflict)
        {
            Item = item.Copy();
            Quotes = item.Sources.Select(id => sources[id].Copy()).ToArray();
            Conflicting = conflict;
        }
    }

    internal sealed partial class Archive
    {
        [DataMember] internal List<MemoryItem> Items = new List<MemoryItem>();

        internal HashSet<Guid> Conflicts()
        {
            var groups = Items.Where(item => !item.Disabled &&
                (item.Kind == MemoryKind.Fact || item.Kind == MemoryKind.Inference))
                .GroupBy(item => new { item.Topic, item.Speaker });
            return new HashSet<Guid>(groups.Where(group => group.Select(item => item.Content).Distinct().Count() > 1)
                .SelectMany(group => group).Select(item => item.Id));
        }
    }

    public sealed partial class MemoryService
    {
        public ProfileEntry[] ReadProfile(Binding binding)
        {
            lock (gate)
            {
                var data = Load(binding);
                var conflicts = data.Conflicts();
                var sources = data.Rows.ToDictionary(row => row.Id);
                return data.Items.Select(item => new ProfileEntry(item, sources, conflicts.Contains(item.Id))).ToArray();
            }
        }

        public Guid Remember(Binding binding, MemoryKind kind, string topic, string content,
                             IEnumerable<Guid> evidence = null, DateTimeOffset? expires = null)
        {
            Guid[] ids = evidence == null ? new Guid[0] : evidence.Distinct().ToArray();
            lock (gate)
            {
                var data = Load(binding);
                if (!binding.Persistent) throw new InvalidOperationException("临时档不建立画像");
                bool note = kind == MemoryKind.Note;
                if (note != (ids.Length == 0)) throw new InvalidOperationException("仅独立备注不绑定证据");
                var sources = data.Rows.Where(row => ids.Contains(row.Id) && row.Active).ToArray();
                if (sources.Length != ids.Length || sources.Any(row => row.Direction != Direction.Peer &&
                    !(kind == MemoryKind.OpenIssue && row.Direction == Direction.Own)))
                    throw new InvalidOperationException("证据缺失、非本会话或方向不符");
                string speaker = null;
                if (!note && data.Kind == ChatKind.Group)
                {
                    var peers = sources.Where(row => row.Direction == Direction.Peer).Select(row => row.Speaker).Distinct().ToArray();
                    if (peers.Length != 1 || peers[0] == null) throw new InvalidOperationException("群成员不明确");
                    speaker = peers[0];
                }
                var item = new MemoryItem(kind, topic, content, sources, speaker, clock(), expires);
                if (!note && data.Items.Any(other => other.Topic == item.Topic && other.Speaker == speaker &&
                    other.Review == Review.Locked && !other.Disabled && !other.Resolved && other.Kind != MemoryKind.Note))
                    throw new InvalidOperationException("已有固定更正");
                data.Items.Add(item);
                Save(binding, data);
                return item.Id;
            }
        }

        public void Correct(Binding binding, Guid id, string content, bool pin = true)
        {
            Update(binding, id, item =>
            {
                item.Content = Require.Text(content);
                item.Review = pin ? Review.Locked : Review.Confirmed;
                item.Verified = clock();
            });
        }

        public void SetReview(Binding binding, Guid id, Review review)
        {
            Update(binding, id, item => { item.Review = Require.Valid(review); item.Verified = clock(); });
        }

        public void SetEnabled(Binding binding, Guid id, bool enabled)
        {
            Update(binding, id, item => item.Disabled = !enabled);
        }

        public void Resolve(Binding binding, Guid id)
        {
            Update(binding, id, item =>
            {
                if (item.Kind != MemoryKind.OpenIssue) throw new InvalidOperationException("不是未决事项");
                item.Resolved = true;
            });
        }

        public void Forget(Binding binding, Guid id) { Update(binding, id, null); }

        void Update(Binding binding, Guid id, Action<MemoryItem> edit)
        {
            lock (gate)
            {
                var data = Load(binding);
                var item = data.Items.SingleOrDefault(candidate => candidate.Id == id);
                if (item == null) throw new InvalidOperationException("记忆不存在或已失效");
                if (edit == null) data.Items.Remove(item);
                else edit(item);
                Save(binding, data);
            }
        }

        public void Recall(Binding binding, Guid id) { ChangeSource(binding, id, SourceState.Recalled, null); }
        public void DeleteSource(Binding binding, Guid id) { ChangeSource(binding, id, SourceState.Deleted, null); }
        public Guid CorrectSource(Binding binding, Guid id, string content)
        {
            return ChangeSource(binding, id, SourceState.Corrected, Require.Text(content));
        }

        Guid ChangeSource(Binding binding, Guid id, SourceState state, string replacement)
        {
            lock (gate)
            {
                var data = Load(binding);
                var row = data.Rows.SingleOrDefault(source => source.Active && source.Id == id);
                if (row == null) throw new InvalidOperationException("来源不存在或已失效");
                row.Change(state, replacement);
                data.Items.RemoveAll(item => item.Sources.Contains(id));
                Save(binding, data);
                return row.Id;
            }
        }
    }
}
