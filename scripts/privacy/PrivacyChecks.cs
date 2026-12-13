using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using IMHelper.Privacy;
using IMHelper.App;

internal static partial class PrivacyChecks
{
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Logs = Path.Combine(Root, "logs");
    const string Marker = "ONLY_SYNTHETIC_PRIVACY_8259";
    static readonly PrivacyTarget Direct = PrivacyTarget.ForSession("test-im", Marker, "synthetic-peer");
    static readonly PrivacyTarget Other = PrivacyTarget.ForSession("test-im-2", Marker, Direct.Contact);
    static DateTimeOffset now = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
    static int count;

    static void Check(bool matches, string label)
    {
        if (!matches) throw new InvalidOperationException(label);
        Console.WriteLine("PASS T18." + label);
        count++;
    }

    static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return true; }
        return false;
    }

    sealed class Revoker : IPrivacyRevoker
    {
        internal Func<PrivacyTarget, bool> Handler = target => true;
        public bool RevokeAndCancel(PrivacyTarget target) { return Handler(target); }
    }

    sealed class Fixture : IPrivacyCleaner
    {
        public PrivacyModule Module { get; private set; }
        internal readonly Guid Revision = Guid.NewGuid();
        internal OwnedArtifact[] Data;
        internal CloudRecord[] Cloud = new CloudRecord[0];
        internal Action<CleanupExecutionContext> OnClean;
        internal Func<PrivacyTarget, bool> OnSupports = target => true;
        internal int Calls;

        internal Fixture(PrivacyModule module, ArtifactKind kind, PrivacyTarget owner)
        {
            Module = module;
            Data = new[] { new OwnedArtifact(owner, kind, Guid.NewGuid()) };
            OnClean = context => Data = new OwnedArtifact[0];
        }

        public bool Supports(PrivacyTarget target) { return OnSupports(target); }
        public void Clean(CleanupExecutionContext context) { Calls++; OnClean(context); }
    }

    sealed class Reader : IPrivacyInventory
    {
        readonly Fixture fixture;
        internal Reader(Fixture value) { fixture = value; }
        public PrivacyModule Module { get { return fixture.Module; } }
        public CleanupInventory Read(PrivacyTarget target)
        {
            return new CleanupInventory(target, Module, fixture.Revision, fixture.Data, fixture.Cloud);
        }
    }

    static Fixture Add(PrivacyRegistry registry, PrivacyModule module, ArtifactKind kind, PrivacyTarget owner)
    {
        var fixture = new Fixture(module, kind, owner);
        registry.Register(fixture, new Reader(fixture));
        return fixture;
    }

    static PrivacyCoordinator Open(string name, PrivacyRegistry registry, Revoker revoker, int timeout = 2000)
    {
        return new PrivacyCoordinator(Path.Combine(Root, name), Logs, revoker, registry, () => now, timeout);
    }

    static CleanupTicket Confirm(PrivacyCoordinator coordinator, PrivacyTarget target)
    {
        return coordinator.ConfirmCleanup(coordinator.RequestCleanup(target).Id, target, true);
    }

    static void Identity()
    {
        var registry = new PrivacyRegistry();
        var modules = new DesktopModules();
        modules.BindPrivacy(registry);
        Check(Throws<InvalidOperationException>(() => modules.BindPrivacy(registry)), "bindOnce");
        Check(Throws<ArgumentException>(() => PrivacyTarget.ForAccount(" ", Marker)) &&
            Throws<ArgumentException>(() => PrivacyTarget.ForGroup(null, Marker, "peer")) &&
            Throws<ArgumentException>(() => PrivacyTarget.ForDrill("", Marker, "peer")), "pluginRequired");
        Check(new[] { typeof(PrivacyTarget), typeof(CleanupTicket), typeof(CleanupDraft), typeof(CloudRecord) }
            .All(type => type.GetProperties().All(property => property.GetSetMethod() == null) &&
                type.GetFields().All(field => field.IsInitOnly)), "immutable");
        string plugin = Direct.PluginId;
        var group = PrivacyTarget.ForGroup(plugin, Marker, Direct.Contact);
        var drill = PrivacyTarget.ForDrill(plugin, Marker, Direct.Contact);
        var account = PrivacyTarget.ForAccount(plugin, Marker);
        var contacts = new[] { Direct, Other, group, drill, PrivacyTarget.ForDrill(plugin, Marker, Direct.Contact, true),
            PrivacyTarget.ForSession(plugin, Marker + "2", Direct.Contact), PrivacyTarget.ForSession(plugin, Marker, "sibling") };
        Check(contacts.Select(target => target.ScopeKey()).Distinct().Count() == contacts.Length &&
            account.Covers(group) && !account.Covers(drill) && !account.Covers(Other) &&
            !PrivacyTarget.ForPlugin(plugin).Covers(drill), "scopeKeys");
        var revoker = new Revoker();
        using (var coordinator = Open("identity", registry, revoker))
        {
            Check(Throws<IOException>(() => Open("identity", registry, revoker)), "exclusive");
            var draft = coordinator.RequestCleanup(Direct);
            Check(Throws<OperationCanceledException>(() => coordinator.ConfirmCleanup(draft.Id, Direct, false)) &&
                Throws<InvalidOperationException>(() => coordinator.ConfirmCleanup(draft.Id, Direct, true)), "decline");
            draft = coordinator.RequestCleanup(Direct);
            Check(Throws<OperationCanceledException>(() => coordinator.ConfirmCleanup(draft.Id, Other, true)) &&
                coordinator.GetTicket(Direct) == null && coordinator.CanAccess(Direct), "switched");
            var tokens = contacts.Select(coordinator.AccessToken).ToArray();
            revoker.Handler = target => target.SameAs(Direct) && !coordinator.CanAccess(Direct) && tokens[0].IsCancellationRequested;
            var ticket = Confirm(coordinator, Direct);
            Check(ticket.Revocation == CleanupState.Verified && tokens[0].IsCancellationRequested &&
                coordinator.AccessToken(Direct).IsCancellationRequested && tokens.Skip(1).All(token => !token.IsCancellationRequested), "syncCancel");
            Check(ticket.Items.Count == 4 && ticket.Items.All(row => row.Status == "未接入") &&
                !ticket.LocalCompletedUtc.HasValue, "missing");
            Check(contacts.Skip(1).All(coordinator.CanAccess), "noCollateral");
            revoker.Handler = target => true;
            Confirm(coordinator, Other);
        }
        var files = Directory.GetFiles(Path.Combine(Root, "identity"), "*.privacy");
        Check(files.Length == 2 && files.All(file => !file.Contains(Marker) &&
            !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(Marker)), "encrypted");
        using (var restored = Open("identity", registry, revoker))
            Check(!restored.CanAccess(Direct) && !restored.CanAccess(Other) && restored.CanAccess(group) &&
                restored.GetTicket(Direct).Id != restored.GetTicket(Other).Id, "restartBlocks");
        File.Copy(files[0], files[1], true);
        Check(Throws<System.Security.Cryptography.CryptographicException>(() => Open("identity", registry, revoker)), "swappedLedger");
    }

    static void FileContention()
    {
        var directory = Path.Combine(Root, "contention");
        var job = new Obligation(new CleanupDraft(Direct), now);
        var path = Path.Combine(directory, Direct.ScopeKey() + ".privacy");
        using (var store = new Ledger(directory))
        {
            store.Save(job);
            using (var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var release = new Thread(() => {
                    SpinWait.SpinUntil(() => File.Exists(path + ".pending"), 2000);
                    Thread.Sleep(60);
                    held.Dispose();
                }) { IsBackground = true };
                release.Start();
                job.Revocation = CleanupState.Failed;
                try { store.Save(job); }
                finally { release.Join(); }
            }
            Check(store.Load().Single().Revocation == CleanupState.Failed && !File.Exists(path + ".pending"), "shortFileLock");
        }
    }

    static int Main()
    {
        try
        {
            Identity();
            FileContention();
            Recovery();
            Faults();
            Check(!File.ReadAllText(Path.Combine(Logs, "privacy.log")).Contains(Marker), "redacted");
            Console.WriteLine("checks=" + count);
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine("FAIL after=" + count + " code=" + error.GetType().Name + " hr=" + error.HResult.ToString("X8"));
            return 1;
        }
    }
}
