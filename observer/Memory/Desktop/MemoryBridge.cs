#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using IMHelper.App;
using IMHelper.Replies;

namespace IMHelper.Memory
{
    internal enum TitleRefusal { MissingProof, ViewConflict, ArchiveConflict }

    internal sealed class VerifiedChatTitle
    {
        internal readonly VerifiedIdentity Identity;
        internal readonly string Value;

        internal VerifiedChatTitle(VerifiedIdentity identity, string value)
        {
            Identity = identity;
            Value = Require.Text(value);
        }
    }

    internal sealed class MemoryBridge
    {
        internal readonly string Root;
        internal Func<ChatScope, string, bool> Allowed { get; set; }
        internal Func<DesktopScope, string, Guid, bool> VerifyCleanup { get; set; }

        internal bool RequestCleanup(DesktopScope scope, string archivePlugin, Guid revision, Func<bool> stillSelected)
        {
            var request = scope.RequestPrivacyCleanup;
            if (request == null || VerifyCleanup == null || scope.Synthetic || scope.SelectedWindow != null ||
                scope.AuthorizedWindow != IntPtr.Zero || !scope.Stop.CanBeCanceled || revision == Guid.Empty) return false;
            Func<bool> verify = () => stillSelected() && request == scope.RequestPrivacyCleanup &&
                scope.CanAccess(archivePlugin) && VerifyCleanup(scope, archivePlugin, revision) &&
                stillSelected() && scope.CanAccess(archivePlugin);
            if (!verify()) return false;
            request(archivePlugin, verify);
            return true;
        }
        readonly DesktopContinuity continuity = new DesktopContinuity();
        internal MemoryBridge(string root) { Root = root; }
        internal event Action<DesktopScope> Invalidated;
        internal event Action<DesktopTurn, MergeResult> Merged;
        internal Func<DesktopTurn, VerifiedChatTitle> ResolveTitle { get; set; }
        internal event Action<DesktopScope, TitleRefusal> TitleRejected;

        void RejectTitle(DesktopScope scope, TitleRefusal reason)
        {
            continuity.Reset(scope);
            var notify = TitleRejected;
            if (notify != null) notify(scope, reason);
        }

        internal void Manage(DesktopScope scope, string plugin, string title, bool create, Action<DesktopArchive> operation)
        {
            var record = new DesktopArchive(Root, scope, plugin, title, create, Allowed);
            try
            {
                using (record)
                {
                    if (record.Chat == null) throw new InvalidOperationException("没有匹配档案。请核对编号和标题，勿按同名合并。");
                    record.Check();
                    operation(record);
                }
            }
            finally { if (record.Service != null && record.Service.Committed) Notify(scope); }
        }

        internal int Sweep(DesktopScope scope, string plugin, string title)
        {
            int updated = 0;
            Manage(scope, plugin, title, false, record =>
            {
                record.Service.ReadHistory(record.Chat);
                if (record.Service.Committed) updated++;
            });
            return updated;
        }

        void Notify(DesktopScope scope)
        {
            continuity.Reset(scope);
            var notify = Invalidated;
            if (notify != null) notify(scope);
        }

        internal void Observe(DesktopTurn turn)
        {
            MergeResult result = null;
            if (!turn.Baseline && turn.Identity != null && turn.Identity.SourcePosition <= 0)
            {
                continuity.Reset(turn.Scope);
                return;
            }
            WithConsent(turn, false, delegate(DesktopArchive archive)
            {
                var rows = turn.View.Rows;
                var observations = rows.Select((bubble, index) => new Observation(
                    bubble.Own ? Direction.Own : Direction.Peer, bubble.Text,
                    turn.Scope.Group && !bubble.Own && index == rows.Length - 1 ? turn.Identity.Speaker : null)).ToArray();
                if (turn.Scope.Group) AlignSpeakers(archive.Service.ReadHistory(archive.Chat).Messages, observations);
                observations[observations.Length - 1].MarkTail(turn.Identity.SourcePosition);
                if (!turn.Verified) return;
                continuity.Resume(turn, archive);
                result = archive.Service.Merge(archive.Chat, turn.Baseline ? Capture.Baseline : Capture.Live, true, observations);
                continuity.Save(turn, archive, result);
            });
            if (result == null) continuity.Reset(turn.Scope);
            var notify = Merged;
            if (result != null && notify != null && turn.Verified) notify(turn, result);
        }

        static void AlignSpeakers(Message[] previous, Observation[] rows)
        {
            for (int length = Math.Min(previous.Length, rows.Length); length > 0; length--)
            {
                int start = previous.Length - length;
                int matched = 0;
                while (matched < length)
                {
                    var stored = previous[start + matched];
                    var current = rows[matched];
                    if (stored.Direction != current.Direction || !stored.HasText(current) ||
                        (current.Speaker != null && stored.Speaker != current.Speaker)) break;
                    matched++;
                }
                if (matched != length) continue;
                for (int index = 0; index < length; index++)
                {
                    var speaker = previous[start + index].Speaker;
                    if (speaker != null && rows[index].Speaker == null)
                        rows[index] = new Observation(rows[index].Direction, rows[index].Text, speaker);
                }
                return;
            }
        }

        internal void Supply(DesktopTurn turn, ReplyContext context)
        {
            WithConsent(turn, true, delegate(DesktopArchive archive)
            {
                var last = turn.View.Rows.Last();
                if (last.Own) return;
                var state = archive.Service.Context(archive.Chat, last.Text);
                if (state.HasGap) return;
                var lines = state.Issues.Concat(state.Relevant).Where(item => item.Kind != MemoryKind.Note &&
                    item.Review != Review.Unconfirmed && (!turn.Scope.Group || item.Speaker == turn.Identity.Speaker))
                    .Select(item => Label(item.Kind) + " · " + item.Topic + "：" + item.Content);
                string value = String.Join("\n", lines);
                if (value.Length == 0 || !turn.Verified || !archive.Service.IsCurrent(archive.Chat, state.Revision)) return;
                var profile = String.IsNullOrEmpty(context.Profile) ? value : context.Profile + "\n" + value;
                if (profile.Length <= 4096) context.Profile = profile;
            });
        }

        internal static string Label(MemoryKind kind)
        {
            switch (kind)
            {
                case MemoryKind.Fact: return "明确事实";
                case MemoryKind.Inference: return "推测（非承诺）";
                case MemoryKind.OpenIssue: return "未决事项";
                default: return "私人备注";
            }
        }

        void WithConsent(DesktopTurn turn, bool profile, Action<DesktopArchive> operation)
        {
            if (!turn.Verified || turn.View == null ||
                turn.View.Rows == null || turn.View.Rows.Length == 0 || !turn.Scope.Stop.CanBeCanceled ||
                turn.View.Rows.Any(row => row == null || String.IsNullOrWhiteSpace(row.Text)) ||
                (turn.Scope.Group && String.IsNullOrWhiteSpace(turn.Identity.Speaker))) return;
            try
            {
                var identity = turn.Identity;
                var proof = ResolveTitle == null ? null : ResolveTitle(turn);
                if (proof == null || proof.Identity != identity || turn.Identity != identity || !turn.Verified)
                {
                    RejectTitle(turn.Scope, TitleRefusal.MissingProof);
                    return;
                }
                if (String.IsNullOrWhiteSpace(turn.View.Title) ||
                    (turn.View.Title != identity.Contact && turn.View.Title != proof.Value))
                {
                    RejectTitle(turn.Scope, TitleRefusal.ViewConflict);
                    return;
                }
                using (var archive = new DesktopArchive(Root, turn.Scope, identity.Plugin, proof.Value, false, Allowed))
                {
                    if (archive.Service == null) return;
                    if (archive.Chat != null)
                    {
                        if (archive.Service.Allowed(archive.Chat, profile) && turn.Verified && turn.Identity == identity)
                            operation(archive);
                        return;
                    }
                }
                RejectTitle(turn.Scope, TitleRefusal.ArchiveConflict);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is SerializationException ||
                      error is CryptographicException || error is ArgumentException)) throw;
                Audit.Write("memory_unavailable type=" + error.GetType().Name);
            }
        }
    }
}
#endif
