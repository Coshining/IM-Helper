#if IMHELPER_APP
using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IMHelper.Context;

namespace IMHelper.App
{
    internal sealed partial class ContextBridge
    {
        static readonly Regex Restricted = new Regex(@"判断|依据|下一步|候选|风险|内部|审批|指令|承诺|保证|预[订定]|预约|" +
            @"价格|报价|金额|[元块￥¥$]|折扣|优惠|退款|支付|转账|订金|定金|合同|授权|密码|验证码|密钥|\p{Cf}|[{}<>]|https?://|\d{6,}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(80));

        internal ManagedFaq ResolveFaq(DesktopTurn turn, string question)
        {
            try
            {
                if (turn == null || turn.Baseline || !turn.Verified || turn.Scope.Synthetic || root == null ||
                    turn.Scope.VerifiedPlugin != turn.Identity.Plugin || string.IsNullOrWhiteSpace(question) || question.Length > 128 ||
                    question.Trim() != question || question.Any(char.IsControl) || Restricted.IsMatch(question.Normalize(NormalizationForm.FormKC))) return null;
                var proof = turn.Identity;
                if (proof.Group && string.IsNullOrWhiteSpace(proof.Speaker)) return null;
                var library = new Knowledge(root, proof.Account, Contact(turn.Scope), session: Editor(turn.Scope));
                var grant = library.Permission();
                if (string.IsNullOrWhiteSpace(grant.Name)) return null;
                var result = library.Search(grant.Name, question);
                if (!result.Eligible || result.Hits.Length != 1) return null;
                var hit = result.Hits[0];
                var item = library.List().SingleOrDefault(entry => entry.Stamp == hit.Stamp && entry.Library == grant.Name);
                Guid source;
                if (item == null || item.Disabled || item.Version <= 0 || !item.Cloud || !item.Automatic || item.Plugin != proof.Plugin ||
                    (proof.Group && !item.GroupPublic) || !Guid.TryParseExact(item.Id, "N", out source) || source == Guid.Empty ||
                    item.Parts.Length != 1 || item.Until <= DateTime.UtcNow.Ticks) return null;
                var part = item.Parts[0];
                if (part.Question != question || string.IsNullOrWhiteSpace(part.Answer) || part.Answer.Length > 160 ||
                    part.Answer.Any(char.IsControl) || Restricted.IsMatch(part.Answer.Normalize(NormalizationForm.FormKC)) ||
                    hit.Quote != "问：" + question + " 答：" + part.Answer || !library.Recheck(result, part.Answer, false) ||
                    grant.Revision != library.Permission().Revision || !turn.Verified || turn.Identity != proof) return null;
                return new ManagedFaq(proof.Plugin, proof.Account, proof.Contact, proof.Group, question, item.Id,
                    hit.Version + ":" + item.Stamp + ":" + grant.Revision, hit.Quote, part.Answer,
                    new DateTime(item.Until, DateTimeKind.Utc), item.GroupPublic, item.Cloud, item.Automatic, false);
            }
            catch (Exception) { return null; }
        }
    }
}
#endif
