#if IMHELPER_APP
using System;
using System.Runtime.Serialization;
using IMHelper.App;

namespace IMHelper.Memory
{
    internal sealed partial class Archive
    {
        [DataMember] internal bool AllowHistory, AllowProfile;
    }

    public sealed partial class MemoryService
    {
        internal Binding OpenDesktop(ChatScope scope, string id, string expectedTitle, bool create)
        {
            lock (gate)
            {
                EnsureOpen();
                var existing = vault.Read(scope.Key(id));
                if (existing == null && !create) return null;
                string title = existing == null ? Require.Text(expectedTitle) : existing.Title;
                if (expectedTitle != null && title != expectedTitle) return null;
                return Attach(new WindowRef("desktop", "local", 1), scope, title, id, IdentityState.UserConfirmed);
            }
        }

        internal void Consent(Binding binding, bool history, bool profile)
        {
            lock (gate)
            {
                var data = Load(binding);
                data.AllowHistory = history;
                data.AllowProfile = profile;
                Save(binding, data);
            }
        }

        internal bool Allowed(Binding binding, bool forProfile)
        {
            lock (gate)
            {
                var data = Load(binding);
                return forProfile ? data.AllowProfile : data.AllowHistory;
            }
        }

        internal void RenameDesktop(Binding binding, string title)
        {
            lock (gate)
            {
                var data = Load(binding);
                data.Title = Require.Text(title);
                data.AllowHistory = data.AllowProfile = false;
                Save(binding, data);
                Invalidate(binding.Key);
            }
        }
    }

    internal sealed class DesktopArchive : IDisposable
    {
        internal readonly MemoryService Service;
        internal readonly Binding Chat;
        internal readonly DesktopScope Scope;

        internal DesktopArchive(string root, DesktopScope scope, string plugin, string expectedTitle, bool create)
        {
            if (scope.Synthetic || scope.Stop.IsCancellationRequested || !scope.Stop.CanBeCanceled)
                throw new OperationCanceledException();
            Scope = scope;
            var chat = new ChatScope(plugin, scope.Account, scope.Group ? ChatKind.Group : ChatKind.Direct);
            if (!create && !Vault.Exists(root, chat.Key(scope.Contact))) return;
            Service = new MemoryService(root, true, null, false);
            try
            {
                scope.Stop.ThrowIfCancellationRequested();
                Chat = Service.OpenDesktop(chat, scope.Contact, expectedTitle, create);
            }
            catch { Dispose(); throw; }
        }

        internal void Check()
        {
            Scope.Stop.ThrowIfCancellationRequested();
            if (Chat == null || !Service.IsCurrent(Chat)) throw new InvalidOperationException("请重新核对档案");
        }

        public void Dispose() { if (Service != null) Service.Dispose(); }
    }
}
#endif
