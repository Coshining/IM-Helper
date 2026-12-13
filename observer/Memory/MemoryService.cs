using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace IMHelper.Memory
{
    public sealed class ExportView
    {
        public readonly string Title;
        public readonly HistoryView History;
        public readonly ProfileEntry[] Profile;

        internal ExportView(Archive archive)
        {
            Title = archive.Title;
            History = new HistoryView(archive);
            Profile = archive.Profile();
        }
    }

    public sealed partial class MemoryService : IDisposable
    {
        readonly object gate = new object();
        readonly Vault vault;
        readonly Func<DateTimeOffset> clock;
        readonly Dictionary<long, Binding> windows = new Dictionary<long, Binding>();
        readonly Dictionary<string, Archive> transient = new Dictionary<string, Archive>();
        long generation;
        bool persistent, disposed;
        internal bool Committed { get; private set; }
        internal Action CheckAccess { get; set; }

        public MemoryService(string directory, bool enablePersistence = false, Func<DateTimeOffset> utcNow = null)
            : this(directory, enablePersistence, utcNow, true) { }

        internal MemoryService(string directory, bool enablePersistence, Func<DateTimeOffset> utcNow, bool sweep)
        {
            clock = utcNow ?? (() => DateTimeOffset.UtcNow);
            vault = new Vault(directory);
            persistent = enablePersistence;
            try { if (sweep) SweepExpired(); }
            catch { vault.Dispose(); throw; }
        }

        public int SweepExpired()
        {
            lock (gate)
            {
                EnsureOpen();
                int changed = 0;
                var now = clock();
                foreach (string file in vault.Files())
                {
                    string key = Path.GetFileNameWithoutExtension(file);
                    var archive = vault.Read(key);
                    if (archive != null && archive.Purge(now))
                    {
                        archive.Revision = Guid.NewGuid();
                        vault.Save(key, archive);
                        Committed = true;
                        changed++;
                    }
                }
                return changed;
            }
        }

        public Binding Bind(WindowRef window, ChatScope scope, string title,
                            string verifiedId = null, bool ambiguous = false)
        {
            lock (gate)
            {
                EnsureOpen();
                Unbind(window.Handle);
                if (scope == null) throw new ArgumentNullException("scope");
                bool known = !ambiguous && !String.IsNullOrWhiteSpace(verifiedId) && !String.IsNullOrWhiteSpace(title);
                if (known && persistent)
                {
                    Archive saved = vault.Read(scope.Key(verifiedId));
                    if (saved != null && saved.Title != title) known = false;
                }
                return Attach(window, scope, title, known ? verifiedId : null,
                              known ? IdentityState.Stable : IdentityState.NeedsConfirmation);
            }
        }

        public Binding Confirm(Binding pending, string userSelectedId)
        {
            lock (gate)
            {
                Validate(pending);
                if (!pending.NeedsConfirmation) throw new InvalidOperationException("已经确认");
                Require.Text(userSelectedId);
                Require.Text(pending.Title);
                Unbind(pending.Window.Handle);
                return Attach(pending.Window, pending.Scope, pending.Title, userSelectedId, IdentityState.UserConfirmed);
            }
        }

        Binding Attach(WindowRef window, ChatScope scope, string title, string id, IdentityState state)
        {
            var current = new Binding(window, ++generation, scope, title, id, state, persistent);
            if (current.Persistent)
            {
                var existing = vault.Read(current.Key);
                if (existing == null) vault.Save(current.Key, new Archive(current));
                else if (existing.Title != title)
                {
                    Invalidate(current.Key);
                    existing.Title = title;
                    Save(current, existing);
                }
            }
            else transient.Add(current.Key, new Archive(current));
            windows.Add(window.Handle, current);
            return current;
        }

        public void SetPersistence(bool enabled)
        {
            lock (gate)
            {
                EnsureOpen();
                if (persistent == enabled) return;
                ClearBindings();
                persistent = enabled;
            }
        }

        public void ClearBindings()
        {
            lock (gate)
            {
                foreach (long handle in windows.Keys.ToArray()) Unbind(handle);
            }
        }

        public bool IsCurrent(Binding binding)
        {
            lock (gate)
            {
                Binding current;
                return binding != null && windows.TryGetValue(binding.Window.Handle, out current) && current == binding;
            }
        }

        public void Close(Binding binding)
        {
            lock (gate) if (IsCurrent(binding)) Unbind(binding.Window.Handle);
        }

        void Unbind(long handle)
        {
            Binding old;
            if (!windows.TryGetValue(handle, out old)) return;
            windows.Remove(handle);
            transient.Remove(old.Key);
            Release(old);
        }

        void Invalidate(string key)
        {
            foreach (var binding in windows.Values.Where(item => item.Key == key).ToArray()) Unbind(binding.Window.Handle);
        }

        void EnsureOpen()
        {
            if (disposed) throw new ObjectDisposedException("MemoryService");
            if (CheckAccess != null) CheckAccess();
        }

        void Validate(Binding binding)
        {
            EnsureOpen();
            if (!IsCurrent(binding)) throw new InvalidOperationException("绑定已失效");
        }

        Archive Load(Binding binding)
        {
            Validate(binding);
            var data = binding.Persistent ? vault.Read(binding.Key) : transient[binding.Key];
            if (data == null) throw new InvalidOperationException("会话已删除");
            if (data.Purge(clock())) Save(binding, data);
            return data;
        }

        void Save(Binding binding, Archive data)
        {
            EnsureOpen();
            data.Revision = Guid.NewGuid();
            if (binding.Persistent)
            {
                vault.Save(binding.Key, data);
                Committed = true;
            }
        }

        public byte[] ExportEncrypted(Binding binding)
        {
            lock (gate)
            {
                Validate(binding);
                if (!binding.Persistent) throw new InvalidOperationException("临时档不可导出");
                return vault.Protect(binding.Key, Load(binding));
            }
        }

        public ExportView InspectExport(ChatScope scope, string localId, byte[] encrypted)
        {
            lock (gate)
            {
                EnsureOpen();
                var archive = vault.Unprotect(scope.Key(localId), encrypted);
                archive.Purge(clock());
                return new ExportView(archive);
            }
        }

        public void Delete(Binding binding)
        {
            lock (gate)
            {
                Validate(binding);
                Invalidate(binding.Key);
                if (binding.Persistent)
                {
                    vault.Delete(binding.Key);
                    Committed = true;
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                ClearBindings();
                disposed = true;
                vault.Dispose();
            }
        }
    }
}
