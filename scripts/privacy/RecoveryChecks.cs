using System;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.Privacy;

internal static partial class PrivacyChecks
{
    static ModuleProgress Row(CleanupTicket ticket, PrivacyModule module)
    {
        return ticket.Items.Single(row => row.Module == module);
    }

    static void Recovery()
    {
        var registry = new PrivacyRegistry();
        var revoker = new Revoker();
        var memory = Add(registry, PrivacyModule.Memory, ArtifactKind.Archive, Direct);
        Check(Throws<InvalidOperationException>(() => Add(registry, PrivacyModule.Memory, ArtifactKind.Profile, Other)), "duplicate");
        var decisions = Add(registry, PrivacyModule.Decisions, ArtifactKind.PendingText, Direct);
        decisions.Data = new[] { decisions.Data[0], new OwnedArtifact(Direct, ArtifactKind.Draft, decisions.Data[0].Id) };
        var learning = Add(registry, PrivacyModule.Learning, ArtifactKind.Style, Direct);
        Guid version = Guid.NewGuid(), resource = Guid.NewGuid();
        learning.Cloud = new[] { new CloudRecord(Direct, version, CloudKind.Model, resource, CloudCleanupState.Requested) };
        DateTimeOffset start;
        using (var coordinator = Open("resume", registry, revoker))
        {
            var draft = coordinator.RequestCleanup(Direct);
            now = now.AddHours(2);
            start = now;
            var ticket = coordinator.ConfirmCleanup(draft.Id, Direct, true);
            Check(ticket.DeadlineUtc == start.AddHours(24) && !ticket.DeadlineMissed &&
                ticket.CloudPending && !ticket.LocalCompletedUtc.HasValue, "deadlineFromConfirmation");
            Check(memory.Calls == 1 && decisions.Calls == 1 && learning.Calls == 1 &&
                Row(ticket, PrivacyModule.Context).State == CleanupState.NotIntegrated, "partial");
            now = start.AddHours(24);
            Check(coordinator.GetTicket(Direct).DeadlineMissed && !ticket.DeadlineMissed, "detachedSnapshot");
        }
        var path = Path.Combine(Root, "resume", Direct.ScopeKey() + ".privacy");
        File.Copy(path, path + ".pending");
        var context = Add(registry, PrivacyModule.Context, ArtifactKind.Binding, Direct);
        now = now.AddHours(1);
        using (var coordinator = Open("resume", registry, revoker))
        {
            coordinator.Recover();
            var ticket = coordinator.GetTicket(Direct);
            Check(ticket.DeadlineMissed && ticket.DeadlineUtc == start.AddHours(24) && ticket.LocalCompletedUtc == now &&
                ticket.CloudPending && !coordinator.CanAccess(Direct) && context.Calls == 1, "overdueCompleted");
            Check(memory.Calls == 1 && decisions.Calls == 1 && learning.Calls == 1, "onlyUnfinished");
            learning.Cloud = new CloudRecord[0];
            var missing = Row(coordinator.RefreshCloud(Direct), PrivacyModule.Learning);
            Check(missing.CloudFailure == CleanupFailure.CloudEvidence && missing.Cloud.Single().Resource == resource,
                "retainMissingResource");
            learning.Cloud = new[] { new CloudRecord(Direct, version, CloudKind.Model, resource, CloudCleanupState.Confirmed) };
            Check(coordinator.RefreshCloud(Direct).CloudPending, "receiptRequired");
            learning.Cloud = new[] { new CloudRecord(Direct, version, CloudKind.Model, resource, CloudCleanupState.ManualRequired) };
            Check(Row(coordinator.RefreshCloud(Direct), PrivacyModule.Learning).Cloud.Single().State ==
                CloudCleanupState.ManualRequired, "manual");
            learning.Cloud = new[] { new CloudRecord(Direct, version, CloudKind.Model, resource, CloudCleanupState.Confirmed, Guid.NewGuid()) };
            Check(!coordinator.RefreshCloud(Direct).CloudPending && learning.Calls == 1, "receiptNoRepeat");
        }
        using (var coordinator = Open("resume", registry, revoker))
        {
            var ticket = coordinator.GetTicket(Direct);
            Check(ticket.DeadlineMissed && !ticket.CloudPending && ticket.LocalCompletedUtc == now, "persistLate");
        }
    }

    static void Faults()
    {
        var registry = new PrivacyRegistry();
        var revoker = new Revoker();
        using (var release = new ManualResetEventSlim())
        using (var coordinator = Open("slow-cancel", registry, revoker, 250))
        {
            var first = coordinator.AccessToken(Direct);
            var second = coordinator.AccessToken(PrivacyTarget.ForGroup(Direct.PluginId, Direct.Account, Direct.Contact));
            var unrelated = coordinator.AccessToken(Other);
            var account = PrivacyTarget.ForAccount(Direct.PluginId, Direct.Account);
            using (first.Register(() => release.Wait(4000)))
            {
                try
                {
                    var ticket = Confirm(coordinator, account);
                    Check(ticket.Revocation == CleanupState.Failed && first.IsCancellationRequested && second.IsCancellationRequested &&
                        !unrelated.IsCancellationRequested && !coordinator.CanAccess(Direct), "parallelCancel");
                }
                finally { release.Set(); }
            }
            coordinator.Recover();
            Check(coordinator.GetTicket(account).Revocation == CleanupState.Verified, "cancelRecovered");
        }
        var memory = Add(registry, PrivacyModule.Memory, ArtifactKind.Archive, Other);
        var decisions = Add(registry, PrivacyModule.Decisions, ArtifactKind.Archive, Direct);
        var context = Add(registry, PrivacyModule.Context, ArtifactKind.PrivateIndex, Direct);
        var learning = Add(registry, PrivacyModule.Learning, ArtifactKind.Style, Direct);
        context.OnClean = value => { throw new IOException(Marker); };
        learning.OnClean = value => { };
        using (var coordinator = Open("faults", registry, null))
        {
            var ticket = Confirm(coordinator, Direct);
            Check(ticket.Revocation == CleanupState.NotIntegrated && !coordinator.CanAccess(Direct) &&
                context.Calls == 0, "noRevoker");
        }
        using (var coordinator = Open("faults", registry, revoker))
        {
            revoker.Handler = target => { throw new Exception(Marker); };
            coordinator.Recover();
            Check(coordinator.GetTicket(Direct).Revocation == CleanupState.Failed && learning.Calls == 0, "revokeFailed");
            revoker.Handler = target => true;
            coordinator.Recover();
            var ticket = coordinator.GetTicket(Direct);
            Check(memory.Calls == 0 && decisions.Calls == 0 && Row(ticket, PrivacyModule.Memory).Failure == CleanupFailure.Ownership &&
                Row(ticket, PrivacyModule.Decisions).Failure == CleanupFailure.Ownership, "denyForeignAndWrongKind");
            Check(Row(ticket, PrivacyModule.Context).Failure == CleanupFailure.Callback &&
                Row(ticket, PrivacyModule.Learning).Failure == CleanupFailure.Residual && learning.Calls == 1, "noSelfReport");
            memory.OnSupports = target => { coordinator.Recover(); return true; };
            decisions.OnSupports = target => false;
            coordinator.Recover();
            ticket = coordinator.GetTicket(Direct);
            Check(Row(ticket, PrivacyModule.Memory).Failure == CleanupFailure.Callback &&
                Row(ticket, PrivacyModule.Decisions).State == CleanupState.NotIntegrated && learning.Calls == 2, "isolateReentry");
        }
        registry = new PrivacyRegistry();
        memory = Add(registry, PrivacyModule.Memory, ArtifactKind.Archive, Direct);
        context = Add(registry, PrivacyModule.Context, ArtifactKind.Binding, Direct);
        using (var release = new ManualResetEventSlim())
        using (var ended = new ManualResetEventSlim())
        using (var coordinator = Open("timeout", registry, revoker, 250))
        {
            memory.OnClean = value => { release.Wait(4000); ended.Set(); };
            var ticket = Confirm(coordinator, Direct);
            Check(Row(ticket, PrivacyModule.Memory).Failure == CleanupFailure.Timeout && context.Calls == 1, "timeoutContinues");
            coordinator.Recover();
            Check(memory.Calls == 1, "timeoutNoOverlap");
            release.Set();
            Check(ended.Wait(2000), "slowExit");
        }
    }
}
