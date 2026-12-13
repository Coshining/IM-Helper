#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Context
{
    public static partial class Checks
    {
        static DesktopTurn ManagedTurn(CancellationToken stop, bool group, string plugin = "offline",
            string account = "test", string contact = "store", string speaker = "member")
        {
            var scope = new DesktopScope(account, contact, group, false, stop);
            var identity = new VerifiedIdentity(plugin, scope.Account, scope.Contact, group, speaker, 1, 1, 1, stop, () => true);
            Require(scope.BindPlugin(identity), "managed-proof");
            return new DesktopTurn(scope, IntPtr.Zero, 1, null, stop, false) { Identity = identity };
        }

        static void ManagedCases(string root)
        {
            using (var stop = new CancellationTokenSource())
            {
                var bridge = new ContextBridge(Path.Combine(root, "faq"));
                var turn = ManagedTurn(stop.Token, false);
                var group = ManagedTurn(stop.Token, true);
                var other = ManagedTurn(stop.Token, false, "other");
                var knowledge = bridge.EditKnowledge(turn.Scope, ignored => { });
                const string question = "周六开门吗";
                var parts = Documents.Answer(question, "九点开门");
                var expiry = DateTime.UtcNow.AddHours(2);
                knowledge.Publish(knowledge.Draft("政策", "营业", "测试", parts, expiry, true));
                knowledge.Bind("政策");
                Require(bridge.ResolveFaq(turn, question) == null, "no-cloud");
                knowledge.Publish(knowledge.Draft("政策", "营业", "测试", parts, expiry, false, true));
                Require(bridge.ResolveFaq(turn, question) == null, "no-auto");
                knowledge.Publish(knowledge.Draft("政策", "营业", "测试", parts, expiry, true, true));
                var first = bridge.ResolveFaq(turn, question);
                Require(first != null && first.AllowAuto && first.AllowCloud && !first.Conflict && !first.Group &&
                    first.UntilUtc == expiry && first.UntilUtc.Kind == DateTimeKind.Utc && first.Answer == "九点开门" &&
                    first.Quote == parts.Single().Text && first.SourceId == knowledge.List().Single().Id, "exact-answer");
                Require(knowledge.Search("政策", "周六").Hits.Length == 1 && bridge.ResolveFaq(turn, "周六") == null, "partial");
                Require(bridge.ResolveFaq(other, question) == null && bridge.ResolveFaq(group, question) == null, "scope");
                Require(bridge.ResolveFaq(ManagedTurn(stop.Token, false, account: "other"), question) == null &&
                    bridge.ResolveFaq(ManagedTurn(stop.Token, false, contact: "other"), question) == null, "private-isolation");
                knowledge.Publish(knowledge.Draft("政策", "营业", "测试", Documents.Answer(question, "十点开门"), expiry, true, true));
                var revised = bridge.ResolveFaq(turn, question);
                Require(revised.SourceId == first.SourceId && revised.Version != first.Version && revised.Answer == "十点开门", "revision");
                knowledge.Bind(null); knowledge.Bind("政策");
                Require(bridge.ResolveFaq(turn, question).Version != revised.Version, "rebind");
                knowledge.Publish(knowledge.Draft("政策", "其他", "测试", parts, expiry, true, true));
                Require(bridge.ResolveFaq(turn, question) == null, "conflict");
                knowledge.Revoke(knowledge.List().Last().Stamp, true);
                knowledge.Publish(knowledge.Draft("政策", "营业", "测试", Documents.Split(parts[0].Text), expiry, true, true));
                Require(bridge.ResolveFaq(turn, question) == null, "imported-quote-not-faq");
                var shared = bridge.EditKnowledge(group.Scope, ignored => { });
                shared.Publish(shared.Draft("政策", "营业", "测试", parts, expiry, true, true));
                shared.Bind("政策");
                Require(shared.Search("政策", question).Hits.Length == 0 && bridge.ResolveFaq(group, question) == null, "group-private");
                shared.Publish(shared.Draft("政策", "营业", "测试", parts, expiry, true, true, true));
                var visible = bridge.ResolveFaq(group, question);
                Require(visible != null && visible.Group && visible.Public && visible.SourceId != first.SourceId, "group-public");
                Require(bridge.ResolveFaq(ManagedTurn(stop.Token, true, contact: "second"), question) == null &&
                    bridge.ResolveFaq(ManagedTurn(stop.Token, true, speaker: ""), question) == null, "group-isolation");
                shared.Publish(shared.Draft("政策", "营业", "测试", parts, expiry, true, true, false));
                Require(bridge.ResolveFaq(group, question) == null && shared.Search("政策", question).Hits.Length == 0, "group-restricted");
                shared.Publish(shared.Draft("政策", "营业", "测试", parts, expiry, true, true, true));
                Require(bridge.ResolveFaq(group, question).Version != visible.Version, "group-regrant");
                shared.Publish(shared.Draft("政策", "营业", "测试", Documents.Answer(question, "内部判断：审批"), expiry, true, true, true));
                Require(bridge.ResolveFaq(group, question) == null, "no-internal-fields");
                shared.Revoke(shared.List().Single().Stamp, false);
                Require(bridge.ResolveFaq(group, question) == null, "disabled");
                shared.Publish(shared.Draft("政策", "营业", "测试", parts, expiry, true, true, true));
                Require(bridge.ResolveFaq(group, question) != null, "active-before-cancel");
                stop.Cancel();
                Require(bridge.ResolveFaq(group, question) == null, "cancelled-faq");
            }
        }
    }
}
#endif
