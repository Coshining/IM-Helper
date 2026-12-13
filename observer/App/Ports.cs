using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Replies;

namespace IMHelper.App
{
    internal sealed class WindowProof
    {
        internal readonly IntPtr Handle;
        internal readonly int Pid, ThreadId;
        internal readonly long ProcessStart, Generation;
        internal readonly CancellationToken Lost;
        internal readonly Func<bool> Valid;

        internal WindowProof(IntPtr handle, int pid, int threadId, long processStart, long generation,
            CancellationToken lost, Func<bool> valid)
        {
            Handle = handle; Pid = pid; ThreadId = threadId; ProcessStart = processStart;
            Generation = generation; Lost = lost; Valid = valid;
        }
    }

    internal sealed class DesktopScope
    {
        internal readonly string Account, Contact;
        internal readonly bool Group, Synthetic;
        internal readonly CancellationToken Stop;
        internal readonly IntPtr AuthorizedWindow;
        internal readonly WindowProof SelectedWindow;
        private Func<string, CancellationToken> access;
        internal string VerifiedPlugin { get; private set; }
        internal Action<string, Func<bool>> RequestPrivacyCleanup { get; set; }

        internal void Protect(Func<string, CancellationToken> check)
        {
            if (check == null || access != null || Synthetic || AuthorizedWindow != IntPtr.Zero || SelectedWindow != null)
                throw new InvalidOperationException();
            access = check;
        }

        internal CancellationToken PrivacyToken(string plugin)
        {
            if (Stop.IsCancellationRequested || String.IsNullOrWhiteSpace(plugin) ||
                (VerifiedPlugin != null && VerifiedPlugin != plugin)) return new CancellationToken(true);
            return access == null ? Stop : access(plugin);
        }

        internal bool CanAccess(string plugin) { return !PrivacyToken(plugin).IsCancellationRequested; }

        internal bool BindPlugin(VerifiedIdentity proof)
        {
            if (proof == null || !proof.Valid(this)) return false;
            VerifiedPlugin = proof.Plugin;
            return true;
        }
        internal DesktopScope(string account, string contact, bool group, bool synthetic, CancellationToken stop)
            : this(account, contact, group, synthetic, stop, IntPtr.Zero) { }

        internal DesktopScope(string account, string contact, bool group, bool synthetic, CancellationToken stop,
            IntPtr authorizedWindow)
            : this(account, contact, group, synthetic, stop, authorizedWindow, null) { }

        internal DesktopScope(string account, string contact, bool group, bool synthetic, CancellationToken stop,
            IntPtr authorizedWindow, WindowProof selectedWindow)
        {
            Account = account; Contact = contact; Group = group; Synthetic = synthetic; Stop = stop;
            AuthorizedWindow = authorizedWindow;
            SelectedWindow = selectedWindow;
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
        internal VerifiedIdentity Identity { get; set; }
        internal bool Verified { get { return Identity != null && !Scope.Stop.IsCancellationRequested &&
            !Stop.IsCancellationRequested && Identity.Valid(Scope); } }
        internal DesktopTurn(DesktopScope scope, IntPtr window, int generation, Snapshot view,
            CancellationToken stop, bool baseline)
        {
            Scope = scope; Window = window; Generation = generation;
            View = view; Stop = stop; Baseline = baseline;
        }
    }

    internal sealed class VerifiedIdentity
    {
        internal readonly string Plugin, Account, Contact, Speaker;
        internal readonly bool Group;
        internal readonly long Binding, Round, Revision, SourcePosition;
        internal readonly CancellationToken Revoked;
        private readonly Func<bool> recheck;

        internal VerifiedIdentity(string plugin, string account, string contact, bool group, string speaker,
            long binding, long round, long revision, CancellationToken revoked, Func<bool> recheck)
            : this(plugin, account, contact, group, speaker, binding, round, revision, revoked, recheck, 0) { }

        internal VerifiedIdentity(string plugin, string account, string contact, bool group, string speaker,
            long binding, long round, long revision, CancellationToken revoked, Func<bool> recheck, long sourcePosition)
        {
            Plugin = plugin; Account = account; Contact = contact; Group = group; Speaker = speaker;
            Binding = binding; Round = round; Revision = revision; Revoked = revoked; this.recheck = recheck;
            SourcePosition = sourcePosition;
        }

        internal bool Valid(DesktopScope scope)
        {
            return !Revoked.IsCancellationRequested && Revoked.CanBeCanceled && !scope.Synthetic &&
                !String.IsNullOrWhiteSpace(Plugin) && Account == scope.Account && Contact == scope.Contact &&
                Group == scope.Group && Binding > 0 && Round > 0 && Revision > 0 && scope.CanAccess(Plugin) &&
                recheck != null && recheck();
        }
    }

    internal sealed class ObservedChat
    {
        internal readonly Snapshot View;
        internal readonly IntPtr Window;
        internal readonly int Generation;
        internal readonly bool Baseline;
        internal readonly VerifiedIdentity Identity;
        internal ObservedChat(Snapshot view, IntPtr window, int generation, bool baseline, VerifiedIdentity identity)
        {
            View = view; Window = window; Generation = generation; Baseline = baseline; Identity = identity;
        }
    }

    internal interface IDesktopObserver : IDisposable
    {
        ObservedChat Current { get; }
        bool Recheck(ObservedChat chat);
    }

    internal interface IDesktopWindowSource : IDesktopObserver
    {
        ObservedChat[] Windows { get; }
        void DisableWindow(IntPtr window);
    }

    internal interface IParallelWindowSource : IDesktopWindowSource
    {
        IDesktopWindowSource OpenRange(DesktopScope scope);
    }

    internal interface ILocalDesktopSuggestions
    {
        Task<Suggestions> PreviewLocalAsync(DesktopTurn turn, string tone);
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
        internal readonly DesktopGate Gate = new DesktopGate();
        internal readonly SortedDictionary<string, Func<DesktopScope, IDesktopObserver>> Observers =
            new SortedDictionary<string, Func<DesktopScope, IDesktopObserver>>();
        internal readonly List<Action<DesktopTurn, ReplyContext>> ContextSources = new List<Action<DesktopTurn, ReplyContext>>();
        internal event Action<DesktopTurn> Observed;
        internal event Action<DesktopScope> ContextInvalidated;

        internal void InvalidateContext(DesktopScope scope)
        {
            if (scope == null) throw new ArgumentNullException("scope");
            var notify = ContextInvalidated;
            if (notify != null) notify(scope);
        }

        private sealed class PositionOwner
        {
            internal readonly long Position;
            internal readonly Guid TurnId;
            private readonly IntPtr window;
            private readonly CancellationToken session, stop, revoked;

            internal PositionOwner(DesktopTurn turn)
            {
                Position = turn.Identity.SourcePosition; TurnId = turn.Id; window = turn.Window;
                session = turn.Scope.Stop; stop = turn.Stop; revoked = turn.Identity.Revoked;
            }

            internal bool OtherWindowActive(DesktopTurn turn)
            {
                return window != turn.Window && !session.IsCancellationRequested &&
                    !stop.IsCancellationRequested && !revoked.IsCancellationRequested;
            }
        }

        private readonly Dictionary<Tuple<string, string, string, bool>, PositionOwner> positions =
            new Dictionary<Tuple<string, string, string, bool>, PositionOwner>();

        private void NotifyObserved(DesktopTurn turn)
        {
            var subscribers = Observed;
            if (subscribers == null) return;
            foreach (Action<DesktopTurn> subscriber in subscribers.GetInvocationList())
            {
                if (!turn.Verified) return;
                subscriber(turn);
            }
        }

        internal bool Publish(DesktopTurn turn)
        {
            if (turn == null || !turn.Verified || turn.View == null || turn.View.Rows == null ||
                turn.View.Rows.Length == 0) return false;
            var proof = turn.Identity;
            if (proof.SourcePosition <= 0)
            {
                if (turn.Baseline) NotifyObserved(turn);
                return false;
            }
            var key = Tuple.Create(proof.Plugin, proof.Account, proof.Contact, proof.Group);
            lock (positions)
            {
                PositionOwner latest;
                if (positions.TryGetValue(key, out latest) && (proof.SourcePosition <= latest.Position ||
                    (turn.Baseline && latest.OtherWindowActive(turn)))) return false;
                positions[key] = new PositionOwner(turn);
            }
            NotifyObserved(turn);
            return OwnsPosition(turn);
        }

        internal bool OwnsPosition(DesktopTurn turn)
        {
            if (turn == null || !turn.Verified) return false;
            var proof = turn.Identity;
            var key = Tuple.Create(proof.Plugin, proof.Account, proof.Contact, proof.Group);
            PositionOwner latest;
            lock (positions) return positions.TryGetValue(key, out latest) && latest.TurnId == turn.Id &&
                latest.Position == proof.SourcePosition;
        }

        internal void Enrich(DesktopTurn turn, ReplyContext context)
        {
            foreach (var source in ContextSources)
            {
                if (!turn.Verified) throw new OperationCanceledException();
                source(turn, context);
            }
            if (!turn.Verified) throw new OperationCanceledException();
        }

        internal DesktopModules()
        {
            RegisterMemory(); RegisterReplies(); RegisterDecisions(); RegisterKnowledge();
            RegisterSkill(); RegisterTraining(); RegisterMoments(); RegisterWeixin(); RegisterPlugins(); RegisterDiagnostics();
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
        partial void RegisterDiagnostics();
    }
}
