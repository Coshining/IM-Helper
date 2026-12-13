using System;
using System.Linq;
using System.Threading;
using IMHelper.App;
using IMHelper.Decisions;
using IMHelper.WeixinDevice;
using IMHelper.Replies;

internal sealed partial class Probe
{
    Reading Frame(Stamp target, string text = "你好", Mark mark = Mark.Member, string recipient = Account, string quote = null)
    {
        return new Reading { Target = target, Window = new IntPtr(17), ProcessStart = 1, Received = UtcNow,
            Continuous = true, AbsolutePositionVerified = true, PublicOnly = true, Unanswered = true,
            GroupVerified = target.Group, WriteAllowed = true, AutoAllowed = true,
            Rows = new[] { new Message(target.Round, target.Speaker ?? target.Chat, text, mark, recipient, quote) } };
    }

    static DesktopScope Scope(Stamp target, CancellationToken token)
    {
        return new DesktopScope { Account = target.Account, Contact = target.Chat, Group = target.Group, Stop = token };
    }

    static Incoming ConvertFrame(Reading frame)
    {
        using (var token = new CancellationTokenSource())
        {
            Require(frame.Valid(Scope(frame.Target, token.Token)), "invalid-frame");
            var context = frame.Context(false);
            var row = context.Round;
            row.SourcePosition = frame.SourcePosition; row.SourcePlugin = VerifiedChat.Plugin;
            return row;
        }
    }

    static bool Gate(Stamp target)
    {
        using (var token = new CancellationTokenSource())
        {
            var turn = new DesktopTurn { Verified = true, Stop = token.Token, Scope = Scope(target, token.Token),
                View = new Snapshot(target.Chat, new[] { new Bubble(false, "你好") }),
                Identity = new VerifiedIdentity("weixin", Account, target.Chat, target.Group, target.Speaker,
                    1, 2, 2, token.Token, () => true, 2) };
            return ManagedGrant.Verified(turn);
        }
    }

    static void GroupCases()
    {
        Case("T06.adapterGreeting", probe => {
            probe.Start(); var next = Target(2);
            var row = ConvertFrame(probe.Frame(next, "你好", Mark.Plain, null));
            Require(Gate(next) && ManagedGrant.Allowed(row.WholeRound), "private-provider");
            probe.Once(probe.Countdown(next, row), Authority.Managed);
        });
        Case("T06.expiringFaq", probe => {
            probe.Start(); var next = Target(2);
            var row = probe.Faq(next, probe.Publish(Chat, false, Answer));
            row.EvidenceUntilUtc = probe.UtcNow.AddSeconds(4);
            var state = probe.Countdown(next, row, Answer); probe.Advance(5);
            Require(probe.Begin(state) == null && probe.engine.Inbox().Length == 1 &&
                probe.engine.History(Chat).Length == 0, "expired-evidence");
        });
        Case("T06.adapterFaq", probe => {
            probe.Start(); var next = Target(2);
            var fact = probe.Faq(next, probe.Publish(Chat, false, Answer));
            var row = ConvertFrame(probe.Frame(next, Query, Mark.Plain, null));
            row.Evidence = fact.Evidence; row.SourceId = fact.SourceId; row.EvidenceUntilUtc = fact.EvidenceUntilUtc;
            probe.engine.Observe(next, row);
            bool can = probe.engine.CanGenerate(next), allowed = ManagedGrant.Allowed(Query);
            Require(can && allowed, "topic=" + row.Topic + " semantic=" + row.Semantic + " canGenerate=" + can + " allowed=" + allowed);
        });
        Case("T22.providerGate", probe => {
            Require(Gate(Target(2)) && ManagedGrant.Allowed("你好"), "private-control");
            Require(Gate(Target(2, Chat, Speaker)), "private=True group=False");
        });
        Case("T22.directOnly", probe => {
            probe.Start(Chat, Speaker);
            var first = Target(2, Chat, Speaker); var other = Target(2, Peer, Speaker);
            var row = ConvertFrame(probe.Frame(first));
            Require(row.Mention == Mention.DirectVerified, "wrong-mention");
            var ready = probe.Countdown(first, row);
            Require(probe.engine.Observe(other, ConvertFrame(probe.Frame(other))) && !probe.engine.CanGenerate(other), "second-group");
            probe.engine.Present(other, Reply());
            Require(probe.engine.Read(Peer).Status == Stage.Preview && probe.engine.History(Peer).Length == 0, "second-auto");
            probe.Once(ready, Authority.Managed);
        });
        Case("T22.visibility", probe => {
            var target = Target(1, Chat, Speaker); var row = probe.InputFor(target); row.Origin = Origin.Baseline;
            var grant = probe.Permission(); grant.GroupVisibilityAccepted = false;
            Require(probe.engine.Observe(target, row) && !probe.engine.Enable(target, grant), "no-visibility");
        });
        Case("T22.typed", probe => probe.Exclude(Mark.Plain, Mention.TypedName, "@本人 你好", null));
        Case("T22.other", probe => probe.Exclude(Mark.Member, Mention.Other, "你好", Peer));
        Case("T22.everyone", probe => probe.Exclude(Mark.All, Mention.Everyone));
        Case("T22.forward", probe => probe.Exclude(Mark.Forward, Mention.Forwarded));
        Case("T22.quote", probe => probe.Exclude(Mark.Member, Mention.Quoted, "你好", Account, "旧提及"));
        Case("T22.plain", probe => probe.Exclude(Mark.Plain, Mention.None));
        Case("T22.unknown", probe => probe.Exclude(Mark.Unknown, Mention.None));
        Case("T22.missingRecipient", probe => probe.Exclude(Mark.Member, Mention.None, "你好", null));
        Case("T22.missingGroup", probe => probe.Exclude(Mark.Member, Mention.None, "你好", Account, null, false));
        foreach (string bad in new[] { "listOnly", "self", "mixed", "noAnchor", "otherGroup" })
            Case("T22." + bad, probe => probe.BadEvidence(bad));
        foreach (string field in new[] { "Speaker", "Mention", "Public", "Answered" })
            Case("T23.recheck" + field, probe => probe.LastCheck(field));
        Case("T23.bargain", probe => probe.Bargain(Speaker));
        Case("T23.twoSpeakers", probe => probe.SwitchMember(false));
        Case("T23.sameSpeaker", probe => {
            probe.Start(Chat, Speaker);
            var first = Target(2, Chat, Speaker); var next = Target(3, Chat, Speaker);
            var old = probe.Countdown(first, ConvertFrame(probe.Frame(first)));
            probe.Advance(1);
            var fresh = probe.Countdown(next, ConvertFrame(probe.Frame(next, "谢谢")), "不客气！");
            Require(old.Intent != fresh.Intent && probe.Begin(old) == null && probe.engine.Inbox().Length == 0, "not-replaced");
            probe.Once(fresh, Authority.Managed);
        });
        Case("T23.alreadyAnswered", probe => probe.SwitchMember(true));
        Case("T23.scope", probe => probe.FreezeOne());
        Case("T23.privateStore", probe => probe.PrivateStore());
        Case("T23.nonpublicInput", probe => probe.NonPublic(true));
        Case("T23.nonpublicDraft", probe => probe.NonPublic(false));
    }

    void Exclude(Mark mark, Mention expected, string body = "你好", string recipient = Account, string quote = null, bool verified = true)
    {
        Start(Chat, Speaker); var next = Target(2, Chat, Speaker);
        var frame = Frame(next, body, mark, recipient, quote); frame.GroupVerified = verified;
        var row = ConvertFrame(frame);
        Require(row.Mention == expected && row.Origin == Origin.Live, "classification=" + row.Mention);
        Require(engine.Observe(next, row) && !engine.CanGenerate(next), "generated");
        engine.Present(next, Reply()); Advance(6);
        Require(engine.Read(Chat).Intent == Guid.Empty && engine.History(Chat).Length == 0, "unexpected-intent");
    }

    void BadEvidence(string bad)
    {
        var next = Target(3, Chat, Speaker); var frame = Frame(next);
        var scope = next;
        if (bad == "listOnly") frame.Rows = new[] { new Message(3, Speaker, "有人@我", Mark.List) };
        if (bad == "self") frame.Rows = new[] { new Message(3, Account, "你好", Mark.Member, Account) };
        if (bad == "mixed") frame.Rows = new[] { new Message(2, "member-B", "谢谢", Mark.Plain), frame.Rows.Single() };
        if (bad == "noAnchor") frame.Rows = new[] { new Message(0, Speaker, "你好", Mark.Member, Account) };
        if (bad == "otherGroup") scope = Target(3, Peer, Speaker);
        using (var token = new CancellationTokenSource())
            Require(!frame.Valid(Scope(scope, token.Token)), "valid-unexpectedly");
    }

    void LastCheck(string field)
    {
        Start(Chat, Speaker); var next = Target(2, Chat, Speaker);
        var state = Countdown(next, ConvertFrame(Frame(next))); Advance(5);
        var changed = Check(state);
        if (field == "Speaker") changed.SpeakerVerified = false;
        if (field == "Mention") changed.DirectMentionVerified = false;
        if (field == "Public") changed.PublicSourcesVerified = false;
        if (field == "Answered") changed.StillUnanswered = false;
        Require(engine.TryBegin(next, state.Intent, Check(state), changed) == null && Begin(state) == null &&
            engine.History(Chat).Length == 0, "not-invalidated");
    }

    void SwitchMember(bool answered)
    {
        Start(Chat, Speaker); var first = Target(2, Chat, Speaker);
        var old = Countdown(first, ConvertFrame(Frame(first)));
        var second = Target(3, Chat, "member-B");
        var frame = answered ? Frame(second, "我已经回答了", Mark.Plain, null) : Frame(second, "您好");
        frame.Unanswered = !answered;
        var row = ConvertFrame(frame);
        Require(row.AlreadyAnswered == answered && engine.Observe(second, row) == !answered, "observed");
        Advance(5);
        Require(Begin(old) == null && !engine.CanGenerate(second) && engine.History(Chat).Length == 0, "old-or-new-auto");
        if (answered) Require(engine.Read(Chat).Status == Stage.Handled && engine.Inbox().Length == 0, "not-skipped");
        else
        {
            var pending = engine.Inbox().SingleOrDefault();
            Require(pending != null && pending.Target.Speaker == "member-B" && pending.Trigger == "您好" &&
                pending.Reason.Contains("MultipleSpeakers"), "joined-or-not-handed-off");
        }
    }

    void FreezeOne()
    {
        Start(Chat, Speaker); Start(Peer, Speaker);
        var other = Target(2, Peer, Speaker); var next = Target(2, Chat, Speaker);
        var active = Countdown(other, ConvertFrame(Frame(other)));
        Notice received = null; engine.Notification += notice => received = notice;
        engine.Observe(next, ConvertFrame(Frame(next, "请给个七折报价")));
        var pending = engine.Inbox().SingleOrDefault();
        Require(pending != null && pending.Target.Chat == Chat && received != null && received.Item == pending.Id &&
            engine.Read(Chat).ManagedUntilUtc <= UtcNow && engine.Read(Peer).Intent == active.Intent, "wrong-group");
        Once(active, Authority.Managed);
    }

    void PrivateStore()
    {
        const string secret = "仅私聊保密报价七折", other = "乙群限定资料";
        var direct = Publish(Chat, false, secret); var peer = Publish(Peer, true, other);
        Require(direct.Search("shop", Query).Hits.Single().Quote.Contains(secret) &&
            peer.Search("shop", Query).Hits.Single().Quote.Contains(other), "missing-controls");
        var group = Publish(Chat, true, Answer);
        var next = Target(2, Chat, Speaker); Start(Chat, Speaker);
        var row = Faq(next, group); row.Mention = ConvertFrame(Frame(next, Query)).Mention;
        Require(group.List().Length == 1 && !row.Evidence.Contains(secret) && !row.Evidence.Contains(other), "cross-scope-hit");
        var pending = Countdown(next, row, Answer);
        Require(pending.Preview.Body == Answer, "private-preview"); Once(pending, Authority.Managed);
    }

    void NonPublic(bool input)
    {
        Start(Chat, Speaker); var next = Target(2, Chat, Speaker); var frame = Frame(next);
        frame.PublicOnly = !input;
        bool observed = engine.Observe(next, ConvertFrame(frame));
        Require(observed != input, "source-gate");
        var draft = Reply("仅私聊内部备注"); draft.PublicGroupSourcesOnly = input;
        Require(engine.Present(next, draft) == null && engine.Read(Chat).Intent == Guid.Empty &&
            engine.History(Chat).Length == 0, "private-draft");
    }
}
