using System;
using System.Threading;

internal sealed class Bubble { internal Bubble(bool own, string text) { } }
internal sealed class Snapshot
{
    internal readonly Bubble[] Rows;
    internal Snapshot(string chat, Bubble[] rows) { Rows = rows; }
}

namespace IMHelper.App
{
    internal sealed class DesktopScope
    {
        internal string Account { get; set; }
        internal string Contact { get; set; }
        internal bool Group { get; set; }
        internal bool Synthetic { get { return false; } }
        internal CancellationToken Stop { get; set; }
    }

    internal interface IDesktopObserver : IDisposable { ObservedChat Current { get; } }
    internal sealed class VerifiedIdentity
    {
        internal readonly string Plugin, Speaker;
        internal readonly long Binding, Round, Revision;
        internal VerifiedIdentity(string plugin, string account, string chat, bool group, string speaker,
            long binding, long round, long revision, CancellationToken token, Func<bool> check, long position)
        {
            Plugin = plugin; Speaker = speaker; Binding = binding; Round = round; Revision = revision;
        }
    }

    internal sealed class ObservedChat
    {
        internal Snapshot View;
        internal IntPtr Window;
        internal int Generation;
        internal bool Baseline;
        internal VerifiedIdentity Identity;
        internal ObservedChat(Snapshot view, IntPtr window, int generation, bool baseline, VerifiedIdentity identity)
        {
            View = view; Window = window; Generation = generation; Baseline = baseline; Identity = identity;
        }
    }

    internal sealed class DesktopTurn
    {
        internal DesktopScope Scope { get; set; }
        internal Snapshot View { get; set; }
        internal IntPtr Window { get; set; }
        internal int Generation { get; set; }
        internal bool Baseline { get; set; }
        internal VerifiedIdentity Identity { get; set; }
        internal CancellationToken Stop { get; set; }
        internal bool Verified { get; set; }
    }
}

namespace IMHelper.Replies
{
    internal sealed class ReplyOwner { internal ReplyOwner(IMHelper.App.VerifiedIdentity identity) { throw new NotSupportedException(); } }
    internal sealed class CloudReplyService { }
    internal sealed class ReplyContext
    {
        internal ReplyEvidence[] Evidence { get; set; }
        internal string Profile { get; set; }
        internal string Skill { get; set; }
        internal string Style { get; set; }
    }
    internal sealed class ReplyEvidence
    {
        internal string Name { get; set; }
        internal string Version { get; set; }
        internal string Location { get; set; }
        internal string Quote { get; set; }
    }
    internal static class Redactor { internal static bool UnsafeOutput(string text) { throw new NotSupportedException(); } }
}
