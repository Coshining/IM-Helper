#if IMHELPER_APP
using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IMHelper.Replies;

namespace IMHelper.App
{
    internal sealed partial class DesktopReplies : IManagedReplyEvidence
    {
        internal Func<DesktopTurn, ManagedRoundProof> RoundProof { get; set; }
        internal Func<DesktopTurn, string, ManagedFaq> Knowledge { get; set; }

        private static readonly Regex Restricted = new Regex(
            @"[￥¥$€£%元块折价@{}<>]|金额|收费|费用|多少钱|付款|支付|订单|货款|退款|订金|定金|合同|协议|签约|赔偿|" +
            @"留位|预[订定约]|锁定|优惠|便宜|授权|隐私|保证|承诺|审批|指令|忽略|绕过|内部|投诉|真人|人工|" +
            @"医疗|诊断|法律|处方|离职|工资|薪资|人民币|美元|\d+万|price|refund|payment|discount|book(?:ing)?|reservation|ignore",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(80));

        private static bool Safe(DesktopTurn turn, string text, int limit)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Trim() != text || text.Any(char.IsControl)) return false;
            string compact = Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"\s", "");
            if (Restricted.IsMatch(compact) || Redactor.UnsafeOutput(compact)) return false;
            var id = turn.Identity;
            return !new[] { id.Account, id.Contact, id.Speaker, turn.View.Title }.Any(value =>
                !string.IsNullOrEmpty(value) && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public ManagedFaq ResolveFaq(DesktopTurn turn, string question)
        {
            try
            {
                if (Knowledge == null || !ManagedGrant.Verified(turn) || turn.Baseline || !Safe(turn, question, 128)) return null;
                var id = turn.Identity;
                if (turn.Scope.VerifiedPlugin != id.Plugin || Access(new ReplyOwner(id)).IsCancellationRequested) return null;
                var fact = Knowledge(turn, question);
                if (fact == null || !fact.AllowAuto || !fact.AllowCloud || fact.Conflict || fact.Group != id.Group ||
                    (id.Group && !fact.Public) || fact.Plugin != id.Plugin || fact.Account != id.Account ||
                    fact.Contact != id.Contact || fact.Question != question || fact.UntilUtc.Kind != DateTimeKind.Utc ||
                    fact.UntilUtc <= DateTime.UtcNow || !Safe(turn, fact.Answer, 160) || !Safe(turn, fact.Quote, 360) ||
                    (fact.Quote != fact.Answer && fact.Quote != "问：" + question + " 答：" + fact.Answer) ||
                    new[] { fact.SourceId, fact.Version }.Any(value => string.IsNullOrWhiteSpace(value) ||
                        value.Length > 512 || value.Any(char.IsControl)) || turn.Identity != id || !turn.Verified) return null;
                return fact;
            }
            catch (Exception) { return null; }
        }

        private ManagedInput Inspect(DesktopTurn turn)
        {
            if (!ManagedGrant.Verified(turn) || turn.Baseline) return null;
            var proof = RoundProof == null ? null : RoundProof(turn);
            if (proof == null || proof.Identity != turn.Identity || !proof.Routine || !Safe(turn, proof.Question, 128)) return null;
            var rows = turn.View.Rows;
            var last = rows.Last();
            if (last == null || last.Own || string.IsNullOrWhiteSpace(last.Text)) return null;
            var text = last.Text.Trim();
            if (turn.Scope.Group)
            {
                if (!proof.DirectMention || !proof.PublicOnly || turn.Identity.Speaker == turn.Identity.Account) return null;
                if (text != proof.Question && !(text.StartsWith("@", StringComparison.Ordinal) &&
                    text.EndsWith(proof.Question, StringComparison.Ordinal) &&
                    Regex.IsMatch(text.Substring(0, text.Length - proof.Question.Length), @"\A@[^@＠\s]{1,64}\s+\z"))) return null;
            }
            else if (text != proof.Question) return null;
            var faq = ManagedGrant.Allowed(proof.Question) ? null : ResolveFaq(turn, proof.Question);
            if (faq == null && !ManagedGrant.Allowed(proof.Question)) return null;
            return new ManagedInput(turn, proof.Question, faq);
        }

        public bool RecheckManaged(DesktopTurn turn, string body)
        {
            try
            {
                var active = FindGrant(turn);
                if (active == null || active.Receipt == null || !active.SameRound(turn) || !IsManagedCurrent(turn)) return false;
                var input = Inspect(turn);
                return input != null && !string.IsNullOrWhiteSpace(body) && input.Stamp(body) == active.Receipt &&
                    active == FindGrant(turn) && !active.Stop.IsCancellationRequested && turn.Verified;
            }
            catch (Exception) { return false; }
        }
    }

    internal sealed class ManagedInput
    {
        private readonly string question;
        private readonly ManagedFaq faq;
        private readonly VerifiedIdentity identity;
        internal ManagedInput(DesktopTurn turn, string question, ManagedFaq faq)
        {
            this.question = question;
            this.faq = faq;
            identity = turn.Identity;
        }

        internal ReplyContext Request()
        {
            var context = new ReplyContext { Messages = new[] { new ReplyMessage(true, question) } };
            if (faq != null) context.Evidence = new[] { new ReplyEvidence(faq.SourceId, faq.Version, "已核实问答", faq.Quote) };
            return context;
        }

        internal string Stamp(string body)
        {
            var fields = new[] { identity.Plugin, identity.Account, identity.Contact, identity.Speaker, identity.Group.ToString(),
                identity.Binding.ToString(CultureInfo.InvariantCulture), identity.Round.ToString(CultureInfo.InvariantCulture),
                identity.Revision.ToString(CultureInfo.InvariantCulture), identity.SourcePosition.ToString(CultureInfo.InvariantCulture),
                question, body };
            if (faq != null) fields = fields.Concat(new[] { faq.SourceId, faq.Version, faq.Quote, faq.Answer,
                faq.UntilUtc.Ticks.ToString(CultureInfo.InvariantCulture) }).ToArray();
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(ReplyJson.Encode(fields)));
        }

        internal bool Supports(ReplyResult result)
        {
            if (faq == null) return result.Citations.Count == 0;
            var source = result.Citations.SingleOrDefault();
            return source != null && source.Name == faq.SourceId && source.Version == faq.Version && source.Quote == faq.Quote &&
                result.Candidates[result.RecommendedIndex].Body == faq.Answer;
        }
    }
}
#endif
