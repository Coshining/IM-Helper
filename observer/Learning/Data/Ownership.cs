using System;
using System.IO;
using System.Linq;

namespace IMHelper.Learning
{
    public sealed class Ownership
    {
        public string Plugin, Account, Contact;
        public bool Drill;
        public Guid Batch;
        public string[] Contributors;

        internal bool Exclusive(string plugin, string account, string contact, bool drill)
        {
            return Batch != Guid.Empty && Plugin == plugin && Account == account && Contact == contact && Drill == drill &&
                Contributors != null && Contributors.Length == 1 && Contributors[0] == contact;
        }
    }

    internal sealed class LearningScope
    {
        internal readonly string Plugin, Account, Contact;
        internal readonly bool Drill;

        internal LearningScope(string plugin, string account, string contact, bool drill)
        {
            Workflow.Require(new[] { plugin, account, contact }.All(value => !String.IsNullOrWhiteSpace(value) &&
                value.Length <= 256 && value.Trim() == value && !value.Any(Char.IsControl)), "请先核实私聊归属。");
            Plugin = plugin; Account = account; Contact = contact; Drill = drill;
        }

        internal string DirectoryFor(string root)
        {
            return Path.Combine(root, Drill ? "drill" : "sessions", Privacy.Hash(Plugin));
        }

        internal static string LocalRoot()
        {
            string root = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(root)) throw new IOException();
            return Path.Combine(root, "IM-Helper", "Learning");
        }

        internal Ownership Approve(Samples samples)
        {
            var owner = new Ownership { Plugin = Plugin, Account = samples.Account, Contact = Contact, Drill = Drill,
                Batch = Guid.NewGuid(), Contributors = samples.Contacts.ToArray() };
            Workflow.Require(Matches(owner), "样本非本账号独占私聊，不能绑定该版本。");
            return owner;
        }

        internal bool Matches(Ownership owner)
        {
            return owner != null && owner.Exclusive(Plugin, Account, Contact, Drill);
        }
    }
}
