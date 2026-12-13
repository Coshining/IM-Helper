#if IMHELPER_APP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using IMHelper.Memory;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void BindMemoryPrivacy(IPrivacyRegistration registry)
        {
            if (RegisteredMemory == null) return;
            string root = RegisteredMemory.Root;
            var access = new MemoryRevocation(root);
            RegisteredMemory.Allowed = access.Allowed;
            RegisteredMemory.VerifyCleanup = access.VerifyCleanup;
            RegisterPrivacyDrain(PrivacyModule.Memory, access.Drain);
            registry.Register(new MemoryCleaner(root), new MemoryInventory(root));
        }
    }

    internal sealed class MemoryRevocation
    {
        readonly string root;
        readonly List<PrivacyTarget> revoked = new List<PrivacyTarget>();

        internal MemoryRevocation(string root) { this.root = root; }

        internal bool Allowed(ChatScope chat, string contact)
        {
            var owner = chat.Kind == ChatKind.Group ? PrivacyTarget.ForGroup(chat.Plugin, chat.Account, contact) :
                PrivacyTarget.ForSession(chat.Plugin, chat.Account, contact);
            lock (revoked) return !revoked.Any(target => target.Covers(owner));
        }

        internal bool VerifyCleanup(DesktopScope scope, string plugin, Guid revision)
        {
            try
            {
                var target = scope.Group ? PrivacyTarget.ForGroup(plugin, scope.Account, scope.Contact) :
                    PrivacyTarget.ForSession(plugin, scope.Account, scope.Contact);
                using (var vault = new Vault(root, false))
                {
                    var current = MemorySnapshot.Load(vault, target);
                    var data = current.Data;
                    return data != null && !data.NotesOnly && current.Inventory.Revision == revision &&
                        Allowed(new ChatScope(data.Plugin, data.Account, data.Kind), data.LocalId);
                }
            }
            catch (Exception) { return false; }
        }

        internal bool Drain(PrivacyTarget target)
        {
            target.Validate();
            if (target.Synthetic) return true;
            lock (revoked)
            {
                if (!revoked.Any(previous => previous.Covers(target))) revoked.Add(target);
            }
            try
            {
                using (var vault = new Vault(root, false))
                {
                    if (!MemorySnapshot.Supports(target)) return true;
                    var current = MemorySnapshot.Load(vault, target);
                    var data = current.Data;
                    if (data != null && (data.AllowHistory || data.AllowProfile))
                    {
                        data.AllowHistory = data.AllowProfile = false;
                        data.Revision = Guid.NewGuid();
                        vault.Save(current.Key, data);
                    }
                    return true;
                }
            }
            catch (IOException) { return false; }
        }
    }

    internal sealed class MemoryInventory : IPrivacyInventory
    {
        readonly string root;
        internal MemoryInventory(string root) { this.root = root; }
        public PrivacyModule Module { get { return PrivacyModule.Memory; } }

        public CleanupInventory Read(PrivacyTarget target)
        {
            if (!MemorySnapshot.Supports(target)) return null;
            try
            {
                using (var vault = new Vault(root, false))
                    return MemorySnapshot.Load(vault, target).Inventory;
            }
            catch (Exception error)
            {
                if (error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is SerializationException || error is CryptographicException || error is System.Xml.XmlException ||
                    error is InvalidDataException) return null;
                throw;
            }
        }
    }

    internal sealed class MemoryCleaner : IPrivacyCleaner
    {
        readonly string root;
        internal MemoryCleaner(string root) { this.root = root; }
        public PrivacyModule Module { get { return PrivacyModule.Memory; } }
        public bool Supports(PrivacyTarget target) { return MemorySnapshot.Supports(target); }

        public void Clean(CleanupExecutionContext context)
        {
            if (context == null || context.TicketId == Guid.Empty || !Supports(context.Target))
                throw new InvalidOperationException("缺少记忆清理凭证");
            context.Stop.ThrowIfCancellationRequested();
            using (var vault = new Vault(root, false))
            {
                var current = MemorySnapshot.Load(vault, context.Target);
                current.Verify(context);
                if (current.Inventory.Artifacts.Count == 0) return;
                var archive = current.Data;
                archive.RetainIndependentNotes();
                context.Stop.ThrowIfCancellationRequested();
                if (archive.Items.Count == 0) vault.Delete(current.Key);
                else vault.Save(current.Key, archive);
            }
        }
    }

    internal sealed class MemorySnapshot
    {
        internal readonly string Key;
        internal readonly Archive Data;
        internal readonly CleanupInventory Inventory;

        MemorySnapshot(string key, Archive data, CleanupInventory inventory)
        {
            Key = key;
            Data = data;
            Inventory = inventory;
        }

        internal static bool Supports(PrivacyTarget target)
        {
            return target != null && (target.Kind == PrivacyTargetKind.Session || target.Kind == PrivacyTargetKind.Group);
        }

        internal static MemorySnapshot Load(Vault vault, PrivacyTarget target)
        {
            target.Validate();
            var scope = new ChatScope(target.PluginId, target.Account, target.Group ? ChatKind.Group : ChatKind.Direct);
            string key = scope.Key(target.Contact);
            if (vault.HasPending(key)) throw new InvalidDataException("档案存在未完成写入");
            var data = vault.Read(key);
            var archiveId = Guid.ParseExact(key.Substring(0, 32), "N");
            var artifacts = new List<OwnedArtifact>();
            if (data != null)
            {
                var owner = data.Kind == ChatKind.Group ? PrivacyTarget.ForGroup(data.Plugin, data.Account, data.LocalId) :
                    PrivacyTarget.ForSession(data.Plugin, data.Account, data.LocalId);
                if (!owner.SameAs(target) || data.Revision == Guid.Empty || data.Rows == null || data.Items == null)
                    throw new InvalidDataException("归属或版本证据不足");
                var messages = new HashSet<Guid>();
                foreach (var row in data.Rows)
                    if (row == null || row.Id == Guid.Empty || !messages.Add(row.Id))
                        throw new InvalidDataException("消息归属不明");
                if (!data.NotesOnly)
                {
                    Require.Text(data.Title);
                    artifacts.Add(new OwnedArtifact(owner, ArtifactKind.Archive, archiveId));
                }
                else if (data.Title != null || data.Rows.Count != 0 || data.AllowHistory || data.AllowProfile || data.HasGap || data.Sequence != 0)
                    throw new InvalidDataException("独立备注与会话数据混合");
                var ids = new HashSet<Guid>(messages) { archiveId };
                foreach (var item in data.Items)
                {
                    if (item == null || item.Id == Guid.Empty || !ids.Add(item.Id) || item.Sources == null ||
                        !Enum.IsDefined(typeof(MemoryKind), item.Kind)) throw new InvalidDataException("记忆证据不完整");
                    if (item.Kind == MemoryKind.Note)
                    {
                        if (item.Sources.Length != 0) throw new InvalidDataException("备注独立性未核实");
                        continue;
                    }
                    if (data.NotesOnly || item.Sources.Length == 0 || !item.Sources.All(messages.Contains))
                        throw new InvalidDataException("画像归属不明");
                    artifacts.Add(new OwnedArtifact(owner, ArtifactKind.Profile, item.Id));
                }
            }
            var snapshot = new CleanupInventory(target, PrivacyModule.Memory, data == null ? archiveId : data.Revision,
                artifacts, new CloudRecord[0]);
            return new MemorySnapshot(key, data, snapshot);
        }

        internal void Verify(CleanupExecutionContext context)
        {
            if (context.Revision != Inventory.Revision || context.Artifacts.Count != Inventory.Artifacts.Count)
                throw new InvalidOperationException("记忆版本或清单已变化");
            var expected = Inventory.Artifacts.ToDictionary(item => item.Id);
            foreach (var item in context.Artifacts)
            {
                OwnedArtifact actual;
                if (item == null || !expected.TryGetValue(item.Id, out actual) || !actual.Owner.SameAs(item.Owner) ||
                    item.Kind != actual.Kind) throw new InvalidOperationException("记忆归属不符");
                expected.Remove(item.Id);
            }
        }
    }
}
#endif
