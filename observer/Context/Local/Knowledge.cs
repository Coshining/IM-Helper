using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Runtime.Serialization;

namespace IMHelper.Context
{
    [Serializable]
    internal sealed class Publication
    {
        internal string Library, Contact, Name, Publisher, Hash, Id, Stamp, Owner;
        internal Passage[] Parts;
        internal int Version;
        internal long Until;
        internal bool Automatic, Disabled;
        [OptionalField] internal string Plugin;
        [OptionalField] internal bool Cloud;
        [OptionalField] internal bool GroupPublic;

        public override string ToString()
        {
            return Library + " / " + Name + " v" + Version + (Disabled ? "（停用）" :
                Until <= DateTime.UtcNow.Ticks ? "（过期）" : Automatic ? "（允许判定）" : "（人工）");
        }
    }

    internal sealed class Citation
    {
        internal readonly string Name, Version, Location, Quote, Stamp;

        internal Citation(string name, string version, string location, string quote, string stamp)
        {
            Name = name; Version = version; Location = location; Quote = quote; Stamp = stamp;
        }

        public override string ToString() { return Name + " · " + Version + " · " + Location + "\r\n" + Quote; }
    }

    internal sealed class Findings
    {
        internal readonly string Library, Query, Reason;
        internal readonly Citation[] Hits;
        internal readonly bool Eligible;

        internal Findings(string library, string query, string reason, Citation[] hits, bool eligible = false)
        {
            Library = library; Query = query; Reason = reason; Hits = hits; Eligible = eligible;
        }

        public override string ToString() { return Reason + "\r\n" + string.Join("\r\n", Hits.Select(hit => hit.ToString())); }
    }

    [Serializable]
    internal sealed class LibraryGrant
    {
        internal string Name, Revision;
    }

    internal sealed class Knowledge
    {
        readonly Store<List<Publication>> store;
        readonly Store<LibraryGrant> grant;
        readonly SessionStore session;
        readonly string plugin;
        readonly string contact, owner;
        readonly Func<DateTime> now;
        internal event Action Changed;

        void Notify()
        {
            var changed = Changed;
            if (changed != null) changed();
        }

        internal static string GrantKey(string account, string contact)
        {
            return Input.Hash(account.Length + ":" + account + contact);
        }

        internal Knowledge(string root, string account, string contact, Func<DateTime> clock = null, SessionStore session = null)
        {
            store = new Store<List<Publication>>(root, account);
            owner = Input.Hash(account);
            this.contact = Input.Required(contact, 256);
            grant = new Store<LibraryGrant>(root, GrantKey(account, contact));
            this.session = session;
            if (session != null)
            {
                if (session.Owner.Account != account || session.Owner.Address != contact || session.Owner.Drill)
                    throw new ContextError("会话归属不符。");
                plugin = session.Owner.Plugin;
            }
            now = clock ?? (() => DateTime.UtcNow);
        }

        internal string Bound() { return Permission().Name; }
        internal LibraryGrant Permission()
        {
            if (session != null) return session.Read().Library ?? new LibraryGrant();
            return grant.Read(item => item);
        }

        internal void Bind(string library)
        {
            if (library != null && !List().Any(item => item.Library == library && !item.Disabled && item.Until > now().Ticks))
                throw new ContextError("该库尚无有效发布版本。");
            var revision = Guid.NewGuid().ToString("N");
            if (session == null) grant.Update(item => { item.Name = library; item.Revision = revision; });
            else session.Update(item => item.Library = new LibraryGrant { Name = library, Revision = revision });
            Notify();
        }

        internal Publication[] List()
        {
            return store.Read(items => items.Where(InScope).ToArray());
        }

        bool InScope(Publication item) { return item.Owner == owner && item.Plugin == plugin && item.Contact == contact; }

        internal Publication Draft(string library, string name, string publisher, Passage[] parts,
            DateTime expires, bool automatic, bool cloud = false, bool groupPublic = false)
        {
            if ((cloud && session == null) || (groupPublic && (session == null || !session.Owner.Group)))
                throw new ContextError("请核验插件、账号及会话后再授权。");
            var draft = new Publication { Library = Input.Required(library), Name = Input.Required(name),
                Plugin = plugin, Cloud = cloud, GroupPublic = groupPublic,
                Publisher = Input.Required(publisher), Parts = parts, Contact = contact, Automatic = automatic, Owner = owner,
                Until = expires.ToUniversalTime().Ticks, Id = Guid.NewGuid().ToString("N") };
            draft.Hash = Digest(draft);
            var existing = List().Where(item => item.Library == library).ToArray();
            var previous = existing.SingleOrDefault(item => item.Name == name);
            if (previous != null) { draft.Id = previous.Id; draft.Version = previous.Version; draft.Stamp = previous.Stamp; }
            Validate(existing, draft);
            return draft;
        }

        static string Digest(Publication draft)
        {
            if (draft.Parts == null || draft.Parts.Length == 0) throw new ContextError("没有可发布片段。");
            return Input.Hash(Encoding.UTF8.GetString(Input.Encode(draft.Parts)));
        }

        void Validate(IEnumerable<Publication> existing, Publication draft)
        {
            if (!InScope(draft) || draft.Until <= now().Ticks || Digest(draft) != draft.Hash)
                throw new ContextError("草稿已变更、过期或范围不符，请重新预览。");
            foreach (var item in existing)
            {
                if (item.Hash == draft.Hash && (item.Id != draft.Id || (!item.Disabled &&
                    item.Until == draft.Until && item.Automatic == draft.Automatic && item.Cloud == draft.Cloud &&
                    item.GroupPublic == draft.GroupPublic)))
                    throw new ContextError("资料重复：" + item.Name);
                if (item.Name == draft.Name && (item.Id != draft.Id || item.Stamp != draft.Stamp))
                    throw new ContextError("当前版本已变更，请重新预览。");
            }
            if (draft.Version > 0 && !existing.Any(item => item.Stamp == draft.Stamp))
                throw new ContextError("原文档已撤销，请重新预览。");
        }

        internal void Publish(Publication draft)
        {
            store.Update(items => {
                Validate(items.Where(item => InScope(item) && item.Library == draft.Library), draft);
                var next = Input.Decode<Publication>(Input.Encode(draft));
                next.Version++; next.Stamp = Guid.NewGuid().ToString("N");
                items.RemoveAll(item => item.Id == draft.Id && InScope(item));
                items.Add(next);
            });
            Notify();
        }

        internal void Revoke(string stamp, bool delete)
        {
            store.Update(items => {
                var item = items.SingleOrDefault(entry => InScope(entry) && entry.Stamp == stamp);
                if (item == null) throw new ContextError("版本已变更，请刷新。");
                if (delete) items.Remove(item);
                else { item.Disabled = true; item.Stamp = Guid.NewGuid().ToString("N"); }
            });
            Notify();
        }

        internal Findings Preview(Publication draft, string query)
        {
            if (!InScope(draft)) throw new ContextError("草稿不属于本会话。");
            return Rank(new[] { draft }, draft.Library, query, true);
        }

        internal Findings Search(string library, string query, bool priorPromiseConflict = false)
        {
            long time = now().Ticks;
            var active = List().Where(item => item.Library == library && !item.Disabled && item.Until > time &&
                (!contact.StartsWith("group:", StringComparison.Ordinal) || item.GroupPublic));
            var result = Rank(active, library, query, false);
            return priorPromiseConflict ? new Findings(library, query, "与既有承诺冲突，请本人核对。", result.Hits) : result;
        }

        static Findings Rank(IEnumerable<Publication> items, string library, string query, bool draft)
        {
            string key = Documents.Normalize(Input.Required(query));
            if (key.Length == 0) throw new ContextError("请填写检索关键词。");
            var words = key.Length == 1 ? new[] { key } : Enumerable.Range(0, key.Length - 1)
                .Select(index => key.Substring(index, 2)).Distinct().ToArray();
            var ranked = (from item in items from part in item.Parts
                          let exact = Documents.Normalize(part.Text).Contains(key)
                          let score = (exact ? 1000 : 0) + words.Count(part.Index.Contains)
                          where score > 0 orderby score descending select new { item, part, exact }).Take(5).ToArray();
            var hits = ranked.Select(hit => new Citation(hit.item.Name, draft ? "草稿" : "v" + hit.item.Version,
                hit.part.Location, hit.part.Text, hit.item.Stamp)).ToArray();
            string reason = hits.Length == 0 ? "未命中有效且有权限的资料。" :
                hits.Length > 1 ? "多条依据可能冲突，请本人核对。" : draft ? "草稿试查，尚未发布。" :
                !ranked[0].item.Automatic ? "仅限人工参考。" : !ranked[0].exact ? "部分命中，依据不足。" : null;
            return new Findings(library, query, reason ?? "仍需核验正文依据及托管策略。", hits, reason == null);
        }

        internal bool Recheck(Findings prior, string body, bool priorPromiseConflict)
        {
            if (prior == null || !prior.Eligible || prior.Hits.Length != 1 || priorPromiseConflict) return false;
            var current = Search(prior.Library, prior.Query);
            if (!current.Eligible || current.Hits[0].Stamp != prior.Hits[0].Stamp) return false;
            string quote = current.Hits[0].Quote;
            string answer = "问：" + prior.Query + " 答：";
            return quote.StartsWith(answer, StringComparison.Ordinal) && quote.Substring(answer.Length) == body;
        }
    }
}
