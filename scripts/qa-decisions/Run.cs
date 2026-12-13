using System;
using System.IO;
using System.Linq;
using IMHelper.Decisions;
using IMHelper.Context;
using State = IMHelper.Decisions.Snapshot;

internal sealed partial class Probe : IClock, IDisposable
{
    const string Account = "offline-owner", Chat = "alpha", Peer = "beta", Speaker = "member-A";
    const string Query = "你们周六开门吗？", Answer = "周六上午十点到下午五点。";
    static int passed, failed, errors;
    static string root;
    readonly string folder;
    DecisionEngine engine;
    public DateTime UtcNow { get; private set; }

    Probe(string name)
    {
        UtcNow = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        Open();
    }

    void Open() { engine = new DecisionEngine(folder, Account, this, "星河暗号"); }
    public void Dispose() { engine.Dispose(); }
    void Advance(double seconds) { UtcNow = UtcNow.AddSeconds(seconds); engine.Tick(); }

    sealed class Mismatch : Exception { internal Mismatch(string why) : base(why) { } }
    static void Require(bool ok, string why) { if (!ok) throw new Mismatch(why); }
    static void Case(string id, Action<Probe> run)
    {
        try
        {
            using (var probe = new Probe(id)) run(probe);
            Console.WriteLine("PASS " + id); passed++;
        }
        catch (Mismatch issue) { Console.WriteLine("FAIL " + id + " " + issue.Message); failed++; }
        catch (Exception error) { Console.WriteLine("ERROR " + id + " " + error.GetType().Name + " " + error.StackTrace); errors++; }
    }

    static int Main(string[] args)
    {
        root = args.Single();
        if (Directory.Exists(root)) return 1;
        PrivateCases();
        GroupCases();
        Console.WriteLine("passed={0} failed={1} errors={2}", passed, failed, errors);
        return errors > 0 ? 1 : failed > 0 ? 2 : 0;
    }

    static Stamp Target(int round, string chat = Chat, string member = null)
    {
        return new Stamp(Account, chat, round, round, 1, 1, 1, member != null, member);
    }

    Incoming InputFor(Stamp target, string text = "你好")
    {
        return new Incoming { WholeRound = text, ReceivedUtc = UtcNow, Origin = Origin.Live,
            Topic = Topic.Greeting, Semantic = Risk.Routine, Matter = "subject", SourcePlugin = "weixin",
            SourcePosition = target.Round, PublicGroupSourcesOnly = true };
    }

    static Draft Reply(string body = "你好！")
    {
        return new Draft { Body = body, Complete = true, Semantic = Risk.Routine, PublicGroupSourcesOnly = true };
    }

    Grant Permission()
    {
        return new Grant { WindowStartUtc = UtcNow, WindowEndUtc = UtcNow.AddMinutes(30), ExplicitSelection = true,
            CanDetectIntervention = true, ContinuousObservation = true, GroupVisibilityAccepted = true,
            Allowed = Topic.Greeting | Topic.Thanks | Topic.Faq };
    }

    void Start(string chat = Chat, string member = null)
    {
        var first = Target(1, chat, member);
        var row = InputFor(first); row.Origin = Origin.Baseline;
        Require(engine.Observe(first, row) && engine.Enable(first, Permission()), "baseline-grant");
        Advance(1);
    }

    static Verification Check(State state)
    {
        return new Verification { Target = state.Target, ExactReadback = state.Preview.Body, TailPosition = state.Target.Round,
            IdentityKnown = true, Authorized = true, TargetBound = true, LatestRound = true, NoIntervention = true,
            EmptyInputBeforeFill = true, NoDialog = true, NoComposition = true, FocusVerified = true,
            MethodVerified = true, DesktopExclusive = true, SpeakerVerified = true, DirectMentionVerified = true,
            PublicSourcesVerified = true, StillUnanswered = true };
    }

    Operation Begin(State state) { return engine.TryBegin(state.Target, state.Intent, Check(state), Check(state)); }

    State Countdown(Stamp target, Incoming input, string body = "你好！")
    {
        Require(engine.Observe(target, input) && engine.CanGenerate(target), "not-generatable");
        Require(engine.Present(target, Reply(body)) != null, "no-preview");
        var state = engine.Read(target.Chat);
        Require(state.Status == Stage.Countdown && state.Intent != Guid.Empty && state.DueUtc == UtcNow.AddSeconds(5), "not-countdown5");
        return state;
    }

    void Once(State state, Authority source)
    {
        if (source == Authority.Managed)
        {
            Advance(4.999); Require(Begin(state) == null, "early"); Advance(.001);
        }
        var op = Begin(state);
        Require(op != null && op.Source == source && op.Status == Stage.Submitting && Begin(state) == null, "submit-once");
        var echo = new Echo { Target = state.Target, FromSelf = true, Kind = EchoKind.NewSelfBubble,
            Position = op.TailPosition + 1, Operation = op.Id, Body = state.Preview.Body };
        Require(engine.ObserveEcho(echo) && !engine.ObserveEcho(echo) && Begin(state) == null &&
            engine.History(state.Target.Chat).Single().Status == Stage.Echoed, "echo-once");
    }

    Knowledge Publish(string chat, bool group, string answer)
    {
        var owner = new SessionOwner("weixin", Account, chat, group, false);
        var book = new Knowledge(folder, Account, owner.Address, () => UtcNow);
        book.Publish(book.Draft("shop", "hours", "qa", Documents.Answer(Query, answer), UtcNow.AddDays(1), true));
        book.Bind("shop");
        return book;
    }

    Incoming Faq(Stamp target, Knowledge book)
    {
        var hit = book.Search(book.Bound(), Query);
        Require(hit.Eligible && book.Recheck(hit, Answer, false), "faq-evidence");
        var row = InputFor(target, Query);
        row.Topic = Topic.Faq; row.Evidence = hit.Hits.Single().Quote;
        row.SourceId = hit.Hits.Single().Stamp; row.EvidenceUntilUtc = new DateTime(book.List().Single().Until, DateTimeKind.Utc);
        return row;
    }
}
