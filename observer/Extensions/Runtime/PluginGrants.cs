using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace IMHelper.Extensions
{
    internal sealed class GrantScope
    {
        internal readonly string Plugin, Account, Contact;
        internal readonly bool Group, Drill;

        internal GrantScope(string plugin, string account = "", string contact = "", bool group = false, bool drill = false)
        {
            if (String.IsNullOrWhiteSpace(plugin) || account == null || contact == null ||
                (contact != "" && account == "") || (contact == "" && (group || drill)) ||
                new[] { plugin, account, contact }.Any(value => value.Trim() != value || value.Length > 256 || value.Any(Char.IsControl)))
                throw new InvalidDataException("grant.scope");
            Plugin = plugin; Account = account; Contact = contact; Group = group; Drill = drill;
        }

        internal bool Covers(GrantScope other)
        {
            return Plugin == other.Plugin && Drill == other.Drill && (Account == "" || Account == other.Account &&
                (Contact == "" || Contact == other.Contact && Group == other.Group));
        }
    }

    internal sealed class GrantRecord
    {
        internal readonly GrantScope Owner;
        internal readonly string Digest;
        internal readonly Guid Id, Revision;
        internal GrantRecord(GrantScope owner, string digest, Guid id, Guid revision)
        {
            if (owner.Contact != "" || digest.Length != 64 || digest.Any(ch => !Uri.IsHexDigit(ch)) ||
                id == Guid.Empty || revision == Guid.Empty) throw new InvalidDataException("grant.record");
            Owner = owner; Digest = digest; Id = id; Revision = revision;
        }
    }

    internal sealed class PluginGrants
    {
        private readonly string folder;
        private readonly object sync = new object();
        private readonly List<GrantScope> denied = new List<GrantScope>();
        private readonly List<GrantLease> live = new List<GrantLease>();
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal PluginGrants(string folder) { this.folder = folder; }

        private string Location(GrantScope owner)
        {
            if (owner.Contact != "") throw new InvalidDataException("grant.session");
            using (var hash = SHA256.Create())
                return Path.Combine(folder, BitConverter.ToString(hash.ComputeHash(Utf8.GetBytes(owner.Plugin + "\0" + owner.Account))) + ".grant");
        }

        internal GrantRecord Read(GrantScope scope)
        {
            lock (sync)
            {
                var file = Location(scope);
                byte[] encrypted;
                try { encrypted = File.ReadAllBytes(file); }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                using (var stream = new MemoryStream(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser)))
                using (var reader = new BinaryReader(stream, Utf8))
                {
                    if (reader.ReadString() != "plugin-review-v1") throw new InvalidDataException("grant.version");
                    var owner = new GrantScope(reader.ReadString(), reader.ReadString());
                    var record = new GrantRecord(owner, reader.ReadString(), new Guid(reader.ReadBytes(16)), new Guid(reader.ReadBytes(16)));
                    if (stream.Position != stream.Length || !scope.Covers(owner) || !owner.Covers(scope))
                        throw new InvalidDataException("grant.owner");
                    return record;
                }
            }
        }

        internal void Remember(GrantScope scope, string digest)
        {
            lock (sync)
            {
                RequireAllowed(scope);
                var old = Read(scope);
                if (old != null && old.Digest == digest) return;
                var record = new GrantRecord(scope, digest, old == null ? Guid.NewGuid() : old.Id, Guid.NewGuid());
                var file = Location(scope);
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream, Utf8))
                {
                    writer.Write("plugin-review-v1"); writer.Write(scope.Plugin); writer.Write(scope.Account);
                    writer.Write(record.Digest); writer.Write(record.Id.ToByteArray()); writer.Write(record.Revision.ToByteArray()); writer.Flush();
                    Directory.CreateDirectory(folder);
                    string temp = file + ".tmp";
                    try
                    {
                        File.WriteAllBytes(temp, ProtectedData.Protect(stream.ToArray(), null, DataProtectionScope.CurrentUser));
                        if (old == null) File.Move(temp, file); else File.Replace(temp, file, null);
                    }
                    finally { File.Delete(temp); }
                }
            }
        }

        internal void Clear(GrantScope scope, Guid revision, Guid id, CancellationToken stop)
        {
            lock (sync)
            {
                stop.ThrowIfCancellationRequested();
                var current = Read(scope);
                if (current == null) return;
                if (current.Revision != revision || current.Id != id) throw new InvalidOperationException("授权缓存已变化");
                stop.ThrowIfCancellationRequested();
                File.Delete(Location(current.Owner));
            }
        }

        private void RequireAllowed(GrantScope scope)
        {
            if (denied.Any(item => item.Covers(scope))) throw new OperationCanceledException();
        }

        internal GrantLease Bind(GrantScope scope, Action revoke)
        {
            lock (sync)
            {
                RequireAllowed(scope);
                var lease = new GrantLease(scope, revoke, item => { lock (sync) live.Remove(item); });
                live.Add(lease);
                return lease;
            }
        }

        internal bool Revoke(GrantScope scope)
        {
            GrantLease[] matches;
            lock (sync)
            {
                if (!denied.Any(item => item.Covers(scope))) denied.Add(scope);
                matches = live.Where(item => scope.Covers(item.Scope)).ToArray();
            }
            bool success = true;
            foreach (var lease in matches)
                try { lease.Revoke(); } catch (Exception) { success = false; }
            return success;
        }
    }

    internal sealed class GrantLease : IDisposable
    {
        internal readonly GrantScope Scope;
        private readonly object sync = new object();
        private bool closed;
        private readonly Action<GrantLease> release;
        private readonly Action revoke;
        internal GrantLease(GrantScope scope, Action revoke, Action<GrantLease> release)
        { Scope = scope; this.revoke = revoke; this.release = release; }
        internal void Commit(Action write)
        {
            lock (sync)
            {
                if (closed) throw new OperationCanceledException();
                write();
            }
        }

        internal void Revoke()
        {
            lock (sync)
            {
                if (closed) return;
                revoke();
                closed = true;
            }
            release(this);
        }

        public void Dispose()
        {
            lock (sync) closed = true;
            release(this);
        }
    }
}
