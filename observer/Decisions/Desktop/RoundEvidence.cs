#if IMHELPER_APP
using System;
using System.Linq;
using System.Text.RegularExpressions;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed partial class DesktopAdapter
    {
        private static readonly Regex Restricted = new Regex(
            @"[￥¥$]|\d+(\.\d+)?\s*(元|块|万|折|%|人民币)|议价|预订|留位|打折|便宜|承诺|按上次|照之前|就这么|就这样|算了吧|内部|授权|保证|付款|退款|转账|同意|验证码|密码|令牌|\p{Cf}",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(80));

        private static string Question(WriteContext data)
        {
            var round = data.Round;
            if (round.Origin != Origin.Live || round.AlreadyAnswered || !data.Continuous || !data.DetectsIntervention ||
                round.Gaps != Gap.None || !String.IsNullOrWhiteSpace(round.Unresolved) ||
                !String.IsNullOrWhiteSpace(round.Quotes) || String.IsNullOrWhiteSpace(round.WholeRound) ||
                round.WholeRound.Any(Char.IsControl) || Restricted.IsMatch(round.WholeRound)) return null;
            if (data.Target.Group && (round.Mention != Mention.DirectVerified || !data.W7 || !round.PublicGroupSourcesOnly ||
                String.IsNullOrWhiteSpace(data.Target.Speaker) || data.Target.Speaker == data.Target.Account)) return null;
            string question = round.WholeRound.Trim();
            if (data.Target.Group && question.StartsWith("@", StringComparison.Ordinal))
            {
                if (String.IsNullOrWhiteSpace(data.VerifiedQuestion) ||
                    !question.EndsWith(data.VerifiedQuestion, StringComparison.Ordinal)) return null;
                question = data.VerifiedQuestion;
            }
            return question.Length > 128 || question.Contains("@") || question.Contains("＠") ? null : question;
        }

        private bool Routine(WriteContext data)
        {
            var probe = data.Round.Copy();
            if (probe.Semantic == Risk.Unrated) probe.Semantic = Risk.Routine;
            probe.Topic = Topic.Greeting;
            return Policy.Review(probe, null, data.Target.Group, clock.UtcNow).Level == Risk.Routine;
        }

        internal ManagedRoundProof Prove(DesktopTurn turn)
        {
            try
            {
                if (turn == null || current == null || turn.Baseline || turn.Scope.Synthetic || !Accessible ||
                    turn.Identity != current.Identity || turn.View != current.View || turn.Scope != current.Scope ||
                    turn.Generation != current.Generation || turn.Window != current.Window || !turn.Verified ||
                    !modules.OwnsPosition(current) || active == null || active.IsCancellationRequested) return null;
                var data = Inspect(turn);
                if (Validate(turn, data) != null || !context.Target.Matches(data.Target)) return null;
                var question = Question(data);
                if (String.IsNullOrWhiteSpace(question) || !Routine(data)) return null;
                return new ManagedRoundProof(turn.Identity, question, data.Round.Mention == Mention.DirectVerified,
                    data.Round.PublicGroupSourcesOnly, true);
            }
            catch (Exception) { return null; }
        }

        private bool ValidFaq(DesktopTurn turn, string question, ManagedFaq faq)
        {
            var identity = turn.Identity;
            return faq != null && faq.Plugin == identity.Plugin && faq.Account == identity.Account &&
                faq.Contact == identity.Contact && faq.Group == identity.Group && faq.Question == question &&
                (!faq.Group || faq.Public) && faq.AllowCloud && faq.AllowAuto && !faq.Conflict &&
                faq.UntilUtc.Kind == DateTimeKind.Utc && faq.UntilUtc > clock.UtcNow &&
                !String.IsNullOrWhiteSpace(faq.SourceId) && !String.IsNullOrWhiteSpace(faq.Version) &&
                !String.IsNullOrWhiteSpace(faq.Quote) && !String.IsNullOrWhiteSpace(faq.Answer) &&
                faq.Answer.Length <= 160 && faq.Quote.Contains(faq.Answer) && !Restricted.IsMatch(faq.Quote);
        }

        private Incoming ClassifyRound(DesktopTurn turn, WriteContext data)
        {
            var round = data.Round.Copy();
            if (turn.Baseline || round.Origin != Origin.Live || round.AlreadyAnswered) return round;
            var question = Question(data);
            if (question == null || !Routine(data))
            {
                round.Gaps |= Gap.Ambiguous;
                return round;
            }
            var topic = Classify(question);
            if (topic == Topic.None)
            {
                round.Topic = Topic.None;
                round.Evidence = round.SourceId = null;
                var evidence = modules.Replies as IManagedReplyEvidence;
                if (evidence == null) return round;
                var faq = evidence.ResolveFaq(turn, question);
                if (!ValidFaq(turn, question, faq)) return round;
                round.SourceId = faq.SourceId; round.Evidence = faq.Quote;
                round.EvidenceUntilUtc = faq.UntilUtc; round.SourceVersion = faq.Version;
                round.ExactAnswer = faq.Answer;
                topic = Topic.Faq;
            }
            round.Topic = topic;
            if (round.Semantic == Risk.Unrated) round.Semantic = Risk.Routine;
            return round;
        }

        private void RevokeGrant(DesktopTurn turn)
        {
            var evidence = modules.Replies as IManagedReplyEvidence;
            if (turn != null && !turn.Scope.Synthetic && evidence != null) evidence.RevokeManaged(turn);
        }
    }
}
#endif
