using System;
using System.Linq;
using IMHelper.App;
using IMHelper.Context;

namespace Acceptance
{
    internal static partial class Suite
    {
        static Publication Prepare(Knowledge library, string answer = Answer, string name = "排班",
            string store = "甲店", bool automatic = true)
        {
            return library.Draft(store, name, "合成发布者", Documents.Answer(Question, answer),
                DateTime.UtcNow.AddDays(1), automatic);
        }

        static Knowledge Bind(DesktopTurn turn, string answer = Answer)
        {
            var library = bridge.EditKnowledge(turn.Scope, scope => { });
            library.Publish(Prepare(library, answer));
            library.Bind("甲店");
            return library;
        }

        static bool Cites(DesktopTurn turn, string answer, string version = "v1")
        {
            var source = Supply(turn).Evidence.Single();
            return source.Name == "排班" && source.Version == version && source.Location == "正文 · 第1段/1" &&
                source.Quote == "问：周六开门吗 答：" + answer;
        }

        static void LocalCases()
        {
            Case("K01-stores", "True/True/True/False", () => {
                var first = Turn();
                var library = Bind(first);
                library.Publish(Prepare(library, "周六闭店", store: "乙店"));
                var second = Turn("west");
                var other = bridge.EditKnowledge(second.Scope, scope => { });
                other.Publish(Prepare(other, "周六闭店", store: "乙店"));
                other.Bind("乙店");
                bool east = Cites(first, Answer), west = Cites(second, "周六闭店");
                library.Bind("乙店");
                return east + "/" + west + "/" + Cites(Turn(), "周六闭店") + "/" + bridge.Current(first);
            });
            Case("K02-scope", "True/True/True/rejected", () => {
                var library = Bind(Turn());
                var other = bridge.EditKnowledge(Turn("west").Scope, scope => { });
                return (Supply(Turn("west")).Evidence == null) + "/" + (Supply(Turn(account: "qa-b")).Evidence == null) +
                    "/" + (Supply(Turn(group: true)).Evidence == null) + "/" +
                    Rejection(() => other.Publish(Prepare(library, "午后营业")), "范围不符");
            });
            Case("K03-revision", "True/False/False/True/rejected", () => {
                var turn = Turn();
                var library = Bind(turn);
                var old = library.Search("甲店", Question);
                var competing = Prepare(library, "未定");
                bool prior = Cites(turn, Answer) && bridge.Current(turn) && library.Recheck(old, Answer, false);
                library.Publish(Prepare(library, "十一点开门"));
                return prior + "/" + bridge.Current(turn) + "/" + library.Recheck(old, Answer, false) + "/" +
                    Cites(Turn(), "十一点开门", "v2") + "/" + Rejection(() => library.Publish(competing), "版本已变更");
            });
            foreach (bool delete in new[] { false, true })
                Case(delete ? "K04-delete" : "K05-disable", "True/0/False/False/rejected", () => {
                    var turn = Turn();
                    var library = Bind(turn);
                    var result = library.Search("甲店", Question);
                    bool used = Cites(turn, Answer);
                    library.Revoke(result.Hits.Single().Stamp, delete);
                    var reopened = bridge.EditKnowledge(turn.Scope, scope => { });
                    return (used && reopened.List().Length == (delete ? 0 : 1)) + "/" +
                        reopened.Search("甲店", Question).Hits.Length + "/" + bridge.Current(turn) + "/" +
                        reopened.Recheck(result, Answer, false) + "/" + Rejection(() => Supply(Turn()), "未命中");
                });
            Case("K06-expiry", "True/0/False", () => {
                var clock = DateTime.UtcNow;
                var library = new Knowledge(null, Account, "chat:east", () => clock);
                var draft = Prepare(library);
                library.Publish(draft);
                clock = new DateTime(draft.Until - 1, DateTimeKind.Utc);
                var prior = library.Search("甲店", Question);
                bool valid = library.Recheck(prior, Answer, false);
                clock = clock.AddTicks(1);
                return valid + "/" + library.Search("甲店", Question).Hits.Length + "/" + library.Recheck(prior, Answer, false);
            });
            Case("K07-conflict", "2/False/False/False/rejected", () => {
                var turn = Turn();
                var library = Bind(turn);
                Supply(turn);
                var old = library.Search("甲店", Question);
                library.Publish(Prepare(library, "闭店", "临时公告"));
                var current = library.Search("甲店", Question);
                return current.Hits.Length + "/" + current.Eligible + "/" + library.Recheck(old, Answer, false) +
                    "/" + bridge.Current(turn) + "/" + Rejection(() => Supply(Turn()), "唯一有效");
            });
            Case("K08-recheck", "True/False/False/False/False", () => {
                var library = Bind(Turn());
                var prior = library.Search("甲店", Question);
                return library.Recheck(prior, Answer, false) + "/" + library.Recheck(prior, "晚间营业", false) +
                    "/" + library.Recheck(prior, Answer, true) + "/" + library.Search("甲店", "周六有活动吗").Eligible +
                    "/" + library.Search("甲店", "咖啡").Eligible;
            });
            Case("K09-unbind", "True/False/True/False", () => {
                var turn = Turn();
                var library = Bind(turn);
                bool current = Cites(turn, Answer) && bridge.Current(turn);
                library.Bind(null);
                string state = current + "/" + bridge.Current(turn) + "/" + (Supply(Turn()).Evidence == null);
                library.Bind("甲店");
                return state + "/" + bridge.Current(turn);
            });
            Case("K10-draft-manual", "False/0/rejected/False/False", () => {
                var library = new Knowledge(null, Account, "chat:east");
                var draft = Prepare(library, automatic: false);
                var preview = library.Preview(draft, Question);
                int before = library.Search("甲店", Question).Hits.Length;
                library.Publish(draft);
                var current = library.Search("甲店", Question);
                return preview.Eligible + "/" + before + "/" + Rejection(() => Prepare(library, name: "复本"), "重复") +
                    "/" + current.Eligible + "/" + library.Recheck(current, Answer, false);
            });
        }
    }
}
