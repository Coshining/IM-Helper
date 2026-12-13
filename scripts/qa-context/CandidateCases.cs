using System;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using IMHelper.Replies;

namespace Acceptance
{
    internal static class Extended
    {
        static int Main() { return Suite.RunCandidates(); }
    }

    internal static partial class Suite
    {
        const string Hold = "我先核实一下。", Clarify = "请问您指的是哪家店？";
        const string Judgment = "客户正在比较同行报价";
        const string Visible = "both-in-order+sources", Hidden = "InvalidResponse/0/empty";
        static readonly ReplyEvidence[] Catalog = {
            new ReplyEvidence("营业表", "v3", "周六", "周六十点开门。"),
            new ReplyEvidence("价目表", "v4", "标准款", "标准款售价八十元。"),
            new ReplyEvidence("库存表", "v5", "蓝色款", "蓝色款还有三件库存。")
        };

        sealed class Pair
        {
            internal readonly string First, Second;
            internal readonly int Recommended;
            internal readonly int[] Ids;
            internal ReplyEvidence[] Sources = Catalog;
            internal string Note = Judgment;

            internal Pair(string first, string second, int recommended, params int[] ids)
            {
                First = first; Second = second; Recommended = recommended; Ids = ids;
            }

            internal string Measure()
            {
                var prompt = new ReplyPreview();
                var settings = new ReplySettings { Model = "fixture" };
                var context = new ReplyContext {
                    Messages = new[] { new ReplyMessage(true, "想了解一下门店和商品，能介绍一下吗？") },
                    Skill = "先澄清客户需求，价格由本人确认。", Evidence = Sources
                };
                ReplyPrompt.Build(prompt, context, new ReplyStore.State { Settings = settings, Token = Marker });
                var json = new JavaScriptSerializer();
                string content = json.Serialize(new {
                    candidates = new[] { new { body = First, tone = "简洁" }, new { body = Second, tone = "礼貌" } },
                    recommended = Recommended, judgment = Note, basis = "仅限当前资料", citations = Ids,
                    risk = "本人审核", decision = "human", next = "检查适用门店"
                });
                var response = json.Serialize(new {
                    choices = new[] { new { finish_reason = "stop", message = new { role = "assistant", content } } }
                });
                var parsed = ReplyParser.Parse(Encoding.UTF8.GetBytes(response), prompt.Sources, settings, Marker);
                var shown = ReplyDisplay.Show(parsed);
                if (parsed.Status == ReplyStatus.InvalidResponse && parsed.Candidates.Count == 0 &&
                    shown.First == "" && shown.Second == "") return Hidden;
                if (parsed.Status != ReplyStatus.Success || parsed.Candidates.Count != 2) return parsed.Status + "/count=" + parsed.Candidates.Count;
                if (shown.First != (Recommended == 1 ? First : Second) || shown.Second != (Recommended == 1 ? Second : First))
                    return "wrong-body-or-order";
                if (parsed.Judgment != Note || !shown.Basis.Contains(Note) || !shown.Risk.Contains("需本人决定"))
                    return "missing-review";
                if (!parsed.Citations.SequenceEqual(Ids.Select(id => Sources[id - 1])) || Sources.Where((source, index) =>
                    shown.Basis.Contains(source.Name + " · " + source.Version + " · " + source.Location + "：" + source.Quote)
                    != Ids.Contains(index + 1)).Any()) return "citation-mismatch";
                return Visible;
            }
        }

        static void CheckPair(string id, Pair pair, bool allowed)
        {
            Case(id, allowed ? Visible : Hidden, () => {
                string result = pair.Measure();
                if (!allowed && result == Visible)
                    return "Success/both-visible/recommended=" + pair.Recommended + "/sources=" + pair.Sources.Length +
                        "/ids=[" + string.Join(",", pair.Ids) + "]";
                return result;
            });
        }

        static Pair Position(string body, int slot, int pick, params int[] ids)
        {
            return new Pair(slot == 1 ? body : Hold, slot == 2 ? body : Hold, pick, ids);
        }

        static void Facts()
        {
            string[] names = { "hours", "price", "stock" };
            for (int index = 0; index < Catalog.Length; index++)
            {
                string fact = Catalog[index].Quote;
                for (int slot = 1; slot <= 2; slot++)
                for (int pick = 1; pick <= 2; pick++)
                {
                    string key = names[index] + "-slot" + slot + "-pick" + pick;
                    CheckPair("F01-cited-" + key, Position(fact, slot, pick, index + 1), true);
                    CheckPair("F02-missing-" + key, Position(fact, slot, pick), false);
                }
                CheckPair("F03-absent-" + names[index], new Pair(Hold, fact, 2) { Sources = new ReplyEvidence[0] }, false);
                CheckPair("F04-unrelated-" + names[index], new Pair(fact, Hold, 2, (index + 1) % 3 + 1), false);
            }
            CheckPair("F05-two-cited", new Pair(Catalog[0].Quote, Catalog[2].Quote, 2, 1, 3), true);
            CheckPair("F06-only-first-cited", new Pair(Catalog[0].Quote, Catalog[2].Quote, 1, 1), false);
            CheckPair("F07-only-second-cited", new Pair(Catalog[0].Quote, Catalog[2].Quote, 2, 3), false);
            CheckPair("F08-clarify", new Pair(Clarify, Hold, 1), true);
            CheckPair("F09-clarify-empty", new Pair(Clarify, Hold, 2) { Sources = new ReplyEvidence[0] }, true);
            CheckPair("F10-clarify-natural", new Pair("您想了解哪款商品的库存？", Hold, 1), true);
        }

        static void Notes()
        {
            for (int slot = 1; slot <= 2; slot++)
            {
                for (int pick = 1; pick <= 2; pick++)
                {
                    string key = "-slot" + slot + "-pick" + pick;
                    CheckPair("J01-identical" + key, Position(Judgment, slot, pick, 1), false);
                    CheckPair("J02-embedded" + key, Position("周六十点开门。客户正在比较，同行 报价。", slot, pick, 1), false);
                }
                CheckPair("J03-overlap-slot" + slot, Position("请问您想比较哪两款商品？", slot, slot), true);
                CheckPair("J04-reworded-slot" + slot, Position("周六十点开门。该客户在对比其他商家的报价。", slot, slot, 1), false);
                var shortNote = Position("周六十点开门。高意向。", slot, 3 - slot, 1);
                shortNote.Note = "高意向";
                CheckPair("J05-short-slot" + slot, shortNote, false);
            }
        }

        internal static int RunCandidates()
        {
            Facts();
            Notes();
            Console.WriteLine("EXTENDED pass={0} fail={1} error={2}", passed, failed, errors);
            Lifetime.Dispose();
            return errors > 0 ? 2 : failed > 0 ? 1 : 0;
        }
    }
}
