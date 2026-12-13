using System;
using System.Linq;
using System.Runtime.Serialization;

namespace IMHelper.Context
{
    [DataContract]
    internal sealed class SessionOwner
    {
        [DataMember(IsRequired = true)] internal readonly string Plugin, Account, Contact;
        [DataMember(IsRequired = true)] internal readonly bool Group, Drill;

        internal SessionOwner(string plugin, string account, string contact, bool group, bool drill)
        {
            Plugin = Input.Required(plugin, 256); Account = Input.Required(account, 256);
            Contact = Input.Required(contact, 256); Group = group; Drill = drill;
        }

        internal string Address { get { return (Group ? "group:" : "chat:") + Contact; } }
        internal string Key { get { return Input.Hash(Convert.ToBase64String(Input.Encode(this))); } }
        internal bool Matches(SessionOwner other)
        {
            return other != null && Plugin == other.Plugin && Account == other.Account && Contact == other.Contact &&
                Group == other.Group && Drill == other.Drill;
        }
    }

    [DataContract]
    internal sealed class SessionBindings
    {
        [DataMember(IsRequired = true)] internal SessionOwner Owner;
        [DataMember(IsRequired = true)] internal Guid Revision;
        [DataMember(IsRequired = true)] internal LibraryGrant Library;
        [DataMember(IsRequired = true)] internal Binding Strategy;
        [DataMember(IsRequired = true)] internal bool Revoked = false;

        internal void Check(SessionOwner owner)
        {
            Guid id;
            if (!owner.Matches(Owner) || Revision == Guid.Empty ||
                (Revoked && (Library != null || Strategy != null)) ||
                (Library != null && (!Guid.TryParseExact(Library.Revision, "N", out id) || id == Guid.Empty)) ||
                (Strategy != null && (Strategy.Scope != owner.Address || !Guid.TryParseExact(Strategy.Revision, "N", out id) || id == Guid.Empty)))
                throw new ContextError("绑定归属或版本无法核验。");
        }
    }

    internal sealed class SessionStore
    {
        readonly string root;
        readonly SessionOwner owner;
        readonly Store<SessionBindings> store;
        readonly Func<bool> valid;
        internal SessionOwner Owner { get { return owner; } }

        internal SessionStore(string root, SessionOwner owner, Func<bool> valid = null)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new ContextError("会话存储不可用。");
            this.root = root; this.owner = owner; this.valid = valid;
            store = new Store<SessionBindings>(root, owner.Key, () => new SessionBindings {
                Owner = owner, Revision = Guid.ParseExact(owner.Key.Substring(0, 32), "N") });
        }

        void Authorize(SessionBindings data)
        {
            if (data.Revoked || (valid != null && !valid())) throw new ContextError("会话权限已失效。");
        }

        internal SessionBindings Read()
        {
            return store.Read(data => { data.Check(owner); Authorize(data); return data; });
        }

        internal void WithAccess(Action use)
        {
            store.Read(data => { data.Check(owner); Authorize(data); use(); return true; });
        }

        internal void Update(Action<SessionBindings> edit)
        {
            store.Update(data => {
                data.Check(owner); Authorize(data);
                edit(data); data.Revision = Guid.NewGuid();
                data.Check(owner); Authorize(data);
            });
        }

        internal TResult Inspect<TResult>(Func<SessionBindings, TResult> inspect, bool write)
        {
            var legacy = new Store<LibraryGrant>(root, Knowledge.GrantKey(owner.Account, owner.Address));
            var skills = new Store<StrategyState>(root, owner.Account);
            return legacy.Read(grant => skills.Read(state => {
                if (grant.Name != null || grant.Revision != null || state.Active.Any(item => item.Scope == owner.Address))
                    throw new ContextError("旧会话绑定缺少插件证据，不能自动清理。");
                return store.Access(data => { data.Check(owner); return inspect(data); }, write);
            }));
        }
    }
}
