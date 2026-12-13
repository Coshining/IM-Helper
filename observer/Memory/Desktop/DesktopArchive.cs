#if IMHELPER_APP
using System;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Memory
{
    internal sealed class DesktopContinuity
    {
        sealed class Tail
        {
            internal string Key;
            internal Guid Revision;
            internal long Position, Binding;
            internal IntPtr Window;
        }

        readonly ConditionalWeakTable<DesktopScope, Tail> tails = new ConditionalWeakTable<DesktopScope, Tail>();

        internal void Reset(DesktopScope scope) { tails.Remove(scope); }

        internal void Resume(DesktopTurn turn, DesktopArchive archive)
        {
            Tail previous;
            if (!tails.TryGetValue(turn.Scope, out previous)) return;
            Reset(turn.Scope);
            if (turn.Baseline || previous.Key != archive.Chat.Key || previous.Position >= turn.Identity.SourcePosition ||
                (previous.Window == turn.Window && previous.Binding != turn.Identity.Binding)) return;
            archive.Service.ResumeDesktop(archive.Chat, previous.Revision);
        }

        internal void Save(DesktopTurn turn, DesktopArchive archive, MergeResult result)
        {
            if (turn.Identity.SourcePosition <= 0 || !archive.Service.AtTail(archive.Chat) || !turn.Verified) return;
            tails.Add(turn.Scope, new Tail { Key = archive.Chat.Key, Revision = result.Revision,
                Position = turn.Identity.SourcePosition, Window = turn.Window, Binding = turn.Identity.Binding });
        }
    }

    internal sealed partial class Archive
    {
        [DataMember] internal bool AllowHistory, AllowProfile;
        [DataMember] internal bool NotesOnly;

        internal void RetainIndependentNotes()
        {
            Items.RemoveAll(item => item.Kind != MemoryKind.Note);
            Rows.Clear();
            Title = null;
            AllowHistory = AllowProfile = HasGap = false;
            Sequence = baselineSequence = baselinePosition = 0;
            NotesOnly = true;
            Revision = Guid.NewGuid();
        }
    }

    public sealed partial class MemoryService
    {
        internal bool AtTail(Binding binding)
        {
            lock (gate) return IsCurrent(binding) && atTail.Contains(binding);
        }

        internal void ResumeDesktop(Binding binding, Guid previous)
        {
            lock (gate)
            {
                var data = Load(binding);
                if (data.AllowHistory && !data.HasGap && data.Rows.Count != 0 && data.Revision == previous)
                    atTail.Add(binding);
            }
        }

        internal Binding OpenDesktop(ChatScope scope, string id, string expectedTitle, bool create, Action<Archive> verify)
        {
            lock (gate)
            {
                EnsureOpen();
                var existing = vault.Read(scope.Key(id));
                if (existing == null && !create) return null;
                if (vault.HasPending(scope.Key(id))) throw new InvalidOperationException("档案存在未完成写入");
                verify(existing);
                EnsureOpen();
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
        readonly Func<ChatScope, string, bool> allowed;
        CancellationTokenSource access;
        ChatScope owner;
        string contact;

        internal DesktopArchive(string root, DesktopScope scope, string plugin, string expectedTitle, bool create,
            Func<ChatScope, string, bool> allowed = null)
        {
            if (scope.Synthetic || scope.Stop.IsCancellationRequested || !scope.Stop.CanBeCanceled)
                throw new OperationCanceledException();
            Scope = scope;
            this.allowed = allowed;
            var chat = new ChatScope(plugin, scope.Account, scope.Group ? ChatKind.Group : ChatKind.Direct);
            if (!create && !Vault.Exists(root, chat.Key(scope.Contact))) return;
            Service = new MemoryService(root, true, null, false);
            try
            {
                scope.Stop.ThrowIfCancellationRequested();
                Chat = Service.OpenDesktop(chat, scope.Contact, expectedTitle, create, existing =>
                {
                    if (existing == null && allowed != null && scope.VerifiedPlugin != plugin)
                        throw new InvalidOperationException("新档案需要已核验插件身份");
                    if (existing != null && existing.NotesOnly && allowed != null)
                        throw new InvalidOperationException("会话已清理，独立备注另管");
                    owner = existing == null ? chat : new ChatScope(existing.Plugin, existing.Account, existing.Kind);
                    contact = existing == null ? scope.Contact : existing.LocalId;
                    access = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop, scope.PrivacyToken(owner.Plugin));
                    Service.CheckAccess = VerifyAccess;
                });
            }
            catch { Dispose(); throw; }
        }

        void VerifyAccess()
        {
            access.Token.ThrowIfCancellationRequested();
            if (!Scope.CanAccess(owner.Plugin) || (allowed != null && !allowed(owner, contact)))
                throw new OperationCanceledException();
        }

        internal string ArchivePlugin { get { Check(); return owner.Plugin; } }

        internal void Check()
        {
            Scope.Stop.ThrowIfCancellationRequested();
            if (Chat == null || !Service.IsCurrent(Chat)) throw new InvalidOperationException("请重新核对档案");
            VerifyAccess();
        }

        public void Dispose()
        {
            if (Service != null) Service.Dispose();
            if (access != null) access.Dispose();
        }
    }
}
#endif
