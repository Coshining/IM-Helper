using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal sealed class DesktopScope
    {
        internal readonly string Account, Contact;
        internal readonly bool Group, Synthetic;
        internal readonly CancellationToken Stop;
        internal DesktopScope(string account, string contact, bool group, bool synthetic, CancellationToken stop)
        {
            Account = account; Contact = contact; Group = group; Synthetic = synthetic; Stop = stop;
        }
    }

    internal sealed class DesktopTurn
    {
        internal readonly Guid Id = Guid.NewGuid();
        internal readonly DesktopScope Scope;
        internal readonly IntPtr Window;
        internal readonly int Generation;
        internal readonly Snapshot View;
        internal readonly CancellationToken Stop;
        internal readonly bool Baseline;
        internal DesktopTurn(DesktopScope scope, IntPtr window, int generation, Snapshot view,
            CancellationToken stop, bool baseline)
        {
            Scope = scope; Window = window; Generation = generation;
            View = view; Stop = stop; Baseline = baseline;
        }
    }

    internal sealed class Suggestions
    {
        internal readonly string First, Second, Basis, Risk;
        internal Suggestions(string first, string second, string basis, string risk)
        {
            First = first; Second = second; Basis = basis; Risk = risk;
        }
    }

    internal interface IDesktopReplies
    {
        Task<Suggestions> GenerateAsync(DesktopTurn turn, string tone, IWin32Window owner);
    }

    internal enum DesktopAction { Confirm, Approve, Manage, TakeOver, Defer, Reject }
    internal interface IDesktopActions
    {
        string BlockReason(DesktopTurn turn, DesktopAction action);
        Task<string> ExecuteAsync(DesktopTurn turn, DesktopAction action, string body, Func<bool> recheck);
        void Invalidate(DesktopTurn turn);
        void Pause();
        int Pending { get; }
        int Managed { get; }
    }

    internal sealed partial class DesktopModules
    {
        internal readonly SortedDictionary<string, Func<DesktopScope, Control>> Pages =
            new SortedDictionary<string, Func<DesktopScope, Control>>();
        internal IDesktopReplies Replies { get; set; }
        internal IDesktopActions Actions { get; set; }

        internal DesktopModules()
        {
            RegisterMemory(); RegisterReplies(); RegisterDecisions(); RegisterKnowledge();
            RegisterSkill(); RegisterTraining(); RegisterMoments(); RegisterWeixin(); RegisterPlugins();
        }

        partial void RegisterMemory();
        partial void RegisterReplies();
        partial void RegisterDecisions();
        partial void RegisterKnowledge();
        partial void RegisterSkill();
        partial void RegisterTraining();
        partial void RegisterMoments();
        partial void RegisterWeixin();
        partial void RegisterPlugins();
    }
}
