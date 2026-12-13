using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace IMHelper.Privacy
{
    public enum PrivacyTargetKind { Plugin, Account, Session, Group, Drill }

    [DataContract]
    public sealed class PrivacyTarget
    {
        [DataMember(IsRequired = true)] public string PluginId { get; private set; }
        [DataMember(IsRequired = true)] public string Account { get; private set; }
        [DataMember(IsRequired = true)] public string Contact { get; private set; }
        [DataMember(IsRequired = true)] public bool Group { get; private set; }
        [DataMember(IsRequired = true)] public PrivacyTargetKind Kind { get; private set; }
        public bool Synthetic { get { return Kind == PrivacyTargetKind.Drill; } }

        private PrivacyTarget(PrivacyTargetKind kind, string plugin, string account, string contact, bool group)
        {
            Kind = kind; PluginId = plugin; Account = account; Contact = contact; Group = group;
            Validate();
        }

        public static PrivacyTarget ForPlugin(string pluginId)
        { return new PrivacyTarget(PrivacyTargetKind.Plugin, pluginId, "", "", false); }

        public static PrivacyTarget ForAccount(string pluginId, string account)
        { return new PrivacyTarget(PrivacyTargetKind.Account, pluginId, account, "", false); }

        public static PrivacyTarget ForSession(string pluginId, string account, string contact)
        { return new PrivacyTarget(PrivacyTargetKind.Session, pluginId, account, contact, false); }

        public static PrivacyTarget ForGroup(string pluginId, string account, string contact)
        { return new PrivacyTarget(PrivacyTargetKind.Group, pluginId, account, contact, true); }

        public static PrivacyTarget ForDrill(string pluginId, string account, string contact, bool group = false)
        { return new PrivacyTarget(PrivacyTargetKind.Drill, pluginId, account, contact, group); }

        private static bool Valid(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Length <= 256 && value.Trim() == value &&
                !value.Any(Char.IsControl) && new UTF8Encoding(false, true).GetByteCount(value) > 0;
        }

        public void Validate()
        {
            bool plugin = Kind == PrivacyTargetKind.Plugin;
            if (!Valid(PluginId) || !Enum.IsDefined(typeof(PrivacyTargetKind), Kind) ||
                (plugin ? Account != "" : !Valid(Account)) ||
                (plugin || Kind == PrivacyTargetKind.Account ? Contact != "" : !Valid(Contact)) ||
                (!Synthetic && Group != (Kind == PrivacyTargetKind.Group)))
                throw new ArgumentException("缺少准确的插件或范围证据");
        }

        public bool SameAs(PrivacyTarget other)
        {
            return other != null && Kind == other.Kind && Group == other.Group && PluginId == other.PluginId &&
                Account == other.Account && Contact == other.Contact;
        }

        public bool Covers(PrivacyTarget other)
        {
            return other != null && PluginId == other.PluginId && Synthetic == other.Synthetic &&
                (Kind == PrivacyTargetKind.Plugin || (Kind == PrivacyTargetKind.Account && Account == other.Account) || SameAs(other));
        }

        public string ScopeKey()
        {
            Validate();
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, new UTF8Encoding(false, true)))
            using (var hash = SHA256.Create())
            {
                writer.Write("IMHelper.Privacy.v1"); writer.Write((int)Kind); writer.Write(Group);
                writer.Write(PluginId); writer.Write(Account); writer.Write(Contact); writer.Flush();
                return BitConverter.ToString(hash.ComputeHash(buffer.ToArray())).Replace("-", "");
            }
        }
    }
}
