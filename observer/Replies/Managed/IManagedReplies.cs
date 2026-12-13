#if IMHELPER_APP
using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal interface IManagedReplies
    {
        Task<Suggestions> GenerateManagedAsync(DesktopTurn turn);
    }

    internal interface IManagedReplyConsent
    {
        Task<bool> AuthorizeManagedAsync(DesktopTurn turn, IWin32Window owner);
        bool IsManagedCurrent(DesktopTurn turn);
        void RevokeManaged();
    }

    internal sealed partial class DesktopModules
    {
        internal Func<DesktopTurn, ManagedRoundProof> ManagedRound { get; set; }
        internal Func<DesktopTurn, string, ManagedFaq> ManagedKnowledge { get; set; }
    }

    internal sealed class ManagedRoundProof
    {
        internal readonly VerifiedIdentity Identity;
        internal readonly string Question;
        internal readonly bool DirectMention, PublicOnly, Routine;
        internal ManagedRoundProof(VerifiedIdentity identity, string question, bool directMention, bool publicOnly, bool routine)
        {
            Identity = identity; Question = question; DirectMention = directMention; PublicOnly = publicOnly; Routine = routine;
        }
    }

    internal sealed class ManagedFaq
    {
        internal readonly string Plugin, Account, Contact, Question, SourceId, Version, Quote, Answer;
        internal readonly bool Group, Public, AllowCloud, AllowAuto, Conflict;
        internal readonly DateTime UntilUtc;
        internal ManagedFaq(string plugin, string account, string contact, bool group, string question, string sourceId,
            string version, string quote, string answer, DateTime untilUtc, bool isPublic, bool allowCloud, bool allowAuto, bool conflict)
        {
            Plugin = plugin; Account = account; Contact = contact; Group = group; Question = question; SourceId = sourceId;
            Version = version; Quote = quote; Answer = answer; UntilUtc = untilUtc; Public = isPublic;
            AllowCloud = allowCloud; AllowAuto = allowAuto; Conflict = conflict;
        }
    }

    internal interface IManagedReplyEvidence
    {
        void RevokeManaged(DesktopTurn turn);
        ManagedFaq ResolveFaq(DesktopTurn turn, string question);
        bool RecheckManaged(DesktopTurn turn, string body);
    }
}
#endif
