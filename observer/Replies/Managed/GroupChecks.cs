#if IMHELPER_APP
using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;

namespace IMHelper.Replies.Checks
{
    internal sealed partial class ManagedChecks
    {
        private DesktopTurn Verified(DesktopScope target, string plugin, int round, string question, string speaker = "member-x")
        {
            var turn = Turn(round, target.Group ? "@receiver " + question : question, target);
            turn.Identity = new VerifiedIdentity(plugin, target.Account, target.Contact, target.Group, speaker, 1,
                round, round, stop.Token, () => true, round);
            if (!target.BindPlugin(turn.Identity)) throw new InvalidOperationException();
            return turn;
        }

        private void GroupChecks(ReplyStore store, Form owner)
        {
            const string question = "周六开门吗？", answer = "上午十点开门。";
            const string model = @"{""choices"":[{""finish_reason"":""stop"",""message"":{""role"":""assistant"",""content"":";
            const string json = @"{""candidates"":[{""body"":""上午十点开门。"",""tone"":""简短""},{""body"":""我再核实一下。"",""tone"":""谨慎""}],
                ""recommended"":1,""judgment"":""营业时间"",""basis"":""营业表"",""citations"":[1],""risk"":""无"",""decision"":""review"",""next"":""核对""}";
            string reply = json;
            var service = new CloudReplyService(store, (request, body, token) => {
                requests++;
                payload = Encoding.UTF8.GetString(body);
                if (respond != null) respond();
                return Task.FromResult(Encoding.UTF8.GetBytes(model + System.Web.HttpUtility.JavaScriptStringEncode(reply, true) +
                    "}}],\"usage\":{\"prompt_tokens\":90,\"completion_tokens\":40}}"));
            });
            var adapter = new DesktopReplies(Supply, account => service, Prompt, TimeSpan.FromMinutes(1));
            var room = new DesktopScope(scope.Account, scope.Contact, true, false, stop.Token);
            var other = new DesktopScope(scope.Account, scope.Contact, true, false, stop.Token);
            var initial = Verified(room, "alpha", 1, question);
            var live = Verified(room, "alpha", 2, question);
            var different = Verified(other, "beta", 1, question);
            var chat = Verified(scope, "alpha", 1, question);
            var privateTurn = Verified(scope, "alpha", 2, question);
            int start = requests, priorReads = reads;
            var until = DateTime.UtcNow.AddHours(1);
            bool direct = true, routine = true, publish = true, cloud = true, auto = true, conflict = false, wrong = false;
            string revision = "r1";
            adapter.RoundProof = turn => new ManagedRoundProof(turn.Identity, turn.View.Rows.Last().Text.Replace("@receiver ", ""),
                direct, publish, routine);
            adapter.Knowledge = (turn, query) => new ManagedFaq(turn.Identity.Plugin, turn.Scope.Account,
                wrong ? "other" : turn.Scope.Contact, turn.Scope.Group, query, "opening", revision,
                "问：" + query + " 答：" + answer, answer, until, publish, cloud, auto, conflict);
            Func<DesktopTurn, bool> blocked = turn => Wait(adapter.GenerateManagedAsync(turn)).First == "";
            Assert(Wait(adapter.AuthorizeManagedAsync(chat, owner)) && blocked(live), "group-default-off");
            Assert(Wait(adapter.AuthorizeManagedAsync(initial, owner)) && Wait(adapter.AuthorizeManagedAsync(different, owner)), "group-grants");
            Assert(adapter.IsManagedCurrent(initial) && adapter.IsManagedCurrent(chat), "concurrent-scopes");
            adapter.RevokeManaged(different);
            Assert(!adapter.IsManagedCurrent(different) && adapter.IsManagedCurrent(initial), "exact-revoke");
            direct = false; Assert(blocked(live), "mention"); direct = true;
            routine = false; Assert(blocked(live), "risk"); routine = true;
            publish = false; Assert(blocked(live), "non-public"); publish = true;
            cloud = false; Assert(blocked(live), "local-only"); cloud = true;
            auto = false; Assert(blocked(live), "no-auto"); auto = true;
            conflict = true; Assert(blocked(live), "conflict"); conflict = false;
            wrong = true; Assert(blocked(live), "other-owner"); wrong = false;
            until = DateTime.UtcNow.AddSeconds(-1); Assert(blocked(live), "expired-source"); until = DateTime.UtcNow.AddHours(1);
            Assert(blocked(Verified(room, "alpha", 2, "报价是多少？")) && blocked(Verified(room, "alpha", 2, "帮我预订")), "important");
            Assert(requests == start, "nothing-posted");
            var shown = Wait(adapter.GenerateManagedAsync(live));
            Assert(shown.First == answer && shown.Basis.Contains("opening") && adapter.RecheckManaged(live, answer), "public-faq");
            Assert(!adapter.RecheckManaged(live, "修改正文") && !adapter.RecheckManaged(Verified(room, "alpha", 2, question, "different"), answer), "exact-answer");
            Assert(!payload.Contains("private-") && !payload.Contains("receiver") && !payload.Contains("member-x") &&
                !payload.Contains(scope.Account) && !payload.Contains(scope.Contact) && reads == priorReads, "minimal-payload");
            revision = "r2";
            Assert(!adapter.RecheckManaged(live, answer), "changed-source");
            Assert(Wait(adapter.GenerateManagedAsync(privateTurn)).First == answer, "private-faq");
            respond = () => revision = "r3";
            Assert(blocked(Verified(room, "alpha", 3, question)), "changed-during-call");
            respond = null;
            reply = json.Replace("[1]", "[]");
            Assert(blocked(Verified(scope, "alpha", 3, question)), "missing-citation");
            adapter.RevokeManaged();
            Assert(!adapter.IsManagedCurrent(initial) && !adapter.IsManagedCurrent(chat), "global-revoke");
        }
    }
}
#endif
