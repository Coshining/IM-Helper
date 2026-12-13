using System;
using System.Linq;

namespace IMHelper.Decisions
{
    public sealed partial class DecisionEngine
    {
        internal bool AcceptsPosition(string chat, string plugin, long position)
        {
            return Run(() => !paused.HasValue && (!sessions.ContainsKey(chat) ||
                sessions[chat].Record.Accepts(plugin, position)));
        }

        public bool CanGenerate(Stamp target)
        {
            return Run(() =>
            {
                Session session = Current(target);
                return session != null && session.State == Stage.Drafting && session.Eligible && !session.Personal &&
                    session.End > now && !Limited(session) && session.Record.Unsettled == null &&
                    Policy.Review(session.Turn, null, target.Group, now, forbidden).Level == Risk.Routine;
            });
        }

        public bool RequireReview(Stamp target, string reason)
        {
            return Run(() =>
            {
                Session session = Current(target);
                if (session == null || !session.Eligible || session.Record.Unsettled != null) return false;
                Freeze(session, reason);
                return true;
            });
        }

        public bool Enable(Stamp target, Grant grant)
        {
            return Run(() =>
            {
                Session session = Current(target);
                if (session == null || session.Record.Unsettled != null || session.Record.Items.Count != 0 ||
                    session.End > now || !grant.ExplicitSelection || !grant.CanDetectIntervention ||
                    !grant.ContinuousObservation || (target.Group && !grant.GroupVisibilityAccepted) ||
                    grant.Allowed == Topic.None || (grant.Allowed & ~(Topic.Greeting | Topic.Thanks | Topic.Faq)) != 0 ||
                    grant.WindowStartUtc.Kind != DateTimeKind.Utc || grant.WindowEndUtc.Kind != DateTimeKind.Utc ||
                    now < grant.WindowStartUtc || now >= grant.WindowEndUtc || grant.Duration <= TimeSpan.Zero) return false;
                session.Invalidate("仅处理新来信", false);
                session.Allowed = grant.Allowed;
                session.Start = now;
                session.End = grant.Duration < grant.WindowEndUtc - now ? now + grant.Duration : grant.WindowEndUtc;
                session.Count = 0;
                return true;
            });
        }

        private bool Limited(Session session)
        {
            return session.Count >= 10 || session.Record.History.Count(op => op.Source == Authority.Managed &&
                now - op.StartedUtc < TimeSpan.FromMinutes(1)) >= 2;
        }

        public bool Observe(Stamp target, Incoming incoming)
        {
            Incoming turn = incoming.Copy();
            return Run(() =>
            {
                if (paused.HasValue || target.Account != vault.Data.Account || !Enum.IsDefined(typeof(Origin), turn.Origin))
                    return false;
                Session session;
                if (!sessions.TryGetValue(target.Chat, out session))
                {
                    var cursor = new Cursor();
                    sessions.Add(target.Chat, session = new Session(cursor));
                    vault.Data.Chats.Add(target.Chat, cursor);
                }
                if (session.Revoked) return false;
                Stamp prior = session.Target;
                Cursor record = session.Record;
                bool live = turn.Origin == Origin.Live;
                if (prior != null && prior.Group != target.Group) return false;
                if (record.SourcePosition > 0)
                {
                    if (!record.Accepts(turn.SourcePlugin, turn.SourcePosition)) return false;
                }
                else if (prior != null && (target.Round < prior.Round || target.Round <= record.ClosedRound ||
                    target.Context < prior.Context || (target.Context == prior.Context &&
                    (session.Turn != null || !target.Matches(prior) || live)))) return false;
                bool other = prior != null && target.Group && prior.Speaker != target.Speaker;
                bool interrupted = other && session.Eligible;
                bool sameRound = turn.SourcePosition == 0 && prior != null && prior.Round == target.Round;
                bool continuing = sameRound && session.Personal;
                session.Invalidate("来信已更新", !target.SameScope(prior) || !live);
                session.Turn = null;
                record.SourcePosition = turn.SourcePosition; record.SourcePlugin = turn.SourcePlugin;
                record.Latest = target; dirty = true;
                if (record.Unsettled != null || record.Closed) return false;
                if (turn.AlreadyAnswered || turn.Origin == Origin.Self || turn.Origin == Origin.System)
                {
                    record.Close(target, record.SourcePosition);
                    record.Status = session.State = Stage.Handled;
                    return false;
                }
                session.Turn = turn;
                session.Personal = continuing || record.Items.Count != 0;
                record.Status = session.State = Stage.Drafting;
                if (target.Group && (String.IsNullOrWhiteSpace(target.Speaker) || (other && sameRound)))
                    turn.Gaps |= Gap.UnclearTarget;
                if (interrupted) turn.Gaps |= Gap.MultipleSpeakers;
                bool triggered = !target.Group || turn.Mention == Mention.DirectVerified;
                session.Eligible = triggered && session.End > now && turn.ReceivedUtc.Kind == DateTimeKind.Utc &&
                    turn.ReceivedUtc > session.Start && turn.ReceivedUtc <= now && live;
                Assessment review = Policy.Review(turn, null, target.Group, now, forbidden);
                bool update = record.Items.Exists(item => item.Matter == turn.Matter);
                if (review.Level == Risk.Block)
                {
                    session.Invalidate(review.Reason, true);
                    return false;
                }
                if (live && (triggered || interrupted || update))
                {
                    if (review.Level == Risk.Personal || update || interrupted ||
                        (session.Eligible && review.Level == Risk.Clarify))
                        Freeze(session, review.Level == Risk.Routine ? "事项已更新，需要重新核对" : review.Reason);
                    else if (session.Eligible && ((session.Allowed & turn.Topic) == 0 || Limited(session)))
                        Freeze(session, "超出允许类型或回复限额");
                }
                return true;
            });
        }

        public Preview Present(Stamp target, Draft candidate)
        {
            Draft draft = candidate.Copy();
            return Run(() =>
            {
                Session session = Current(target);
                if (session == null || session.Turn == null || session.Record.Unsettled != null ||
                    session.Record.Closed) return null;
                bool automatic = session.Eligible && session.State == Stage.Drafting;
                session.Invalidate("已重新拟稿", false);
                Assessment review = Policy.Review(session.Turn, draft, target.Group, now, forbidden);
                if (review.Level == Risk.Block)
                {
                    session.Invalidate(review.Reason, true);
                    return null;
                }
                session.Final = draft;
                session.Visible = new Preview(target, draft.Body, review, now.AddMinutes(10));
                session.State = Stage.Preview; session.Reason = review.Reason;
                if (review.Level == Risk.Personal || session.Personal || (automatic && review.Level != Risk.Routine))
                {
                    Freeze(session, review.Level == Risk.Routine ? "需本人复核原事项" : review.Reason);
                }
                else if (automatic)
                {
                    session.Eligible = true;
                    session.State = Stage.Countdown; session.Source = Authority.Managed;
                    session.Intent = Guid.NewGuid(); session.Approved = session.Start; session.Due = now.AddSeconds(5);
                }
                return session.Visible;
            });
        }

        public bool Confirm(Preview displayed, Authority source)
        {
            return Run(() =>
            {
                Session session = displayed == null ? null : Current(displayed.Target);
                if (session == null || session.State != Stage.Preview || session.Visible != displayed ||
                    source != (session.Personal ? Authority.PersonalApproval : Authority.Confirm) ||
                    (displayed.Target.Group && String.IsNullOrWhiteSpace(displayed.Target.Speaker))) return false;
                session.State = Stage.Confirmed; session.Source = source;
                session.Intent = Guid.NewGuid(); session.Approved = now; session.Due = now;
                session.End = default(DateTime);
                return true;
            });
        }
    }
}
