using System;
using System.Linq;

namespace IMHelper.Decisions
{
    public sealed partial class DecisionEngine
    {
        private static bool Bound(Verification check, Session session)
        {
            Stamp target = session.Target;
            return target.Matches(check.Target) && check.IdentityKnown && check.Authorized &&
                check.TargetBound && check.LatestRound && check.NoIntervention && check.MethodVerified &&
                check.StillUnanswered && check.TailPosition >= 0 && check.EmptyInputBeforeFill &&
                (!target.Group || (check.SpeakerVerified && check.PublicSourcesVerified &&
                (session.Source != Authority.Managed || check.DirectMentionVerified)));
        }

        private static bool Available(Verification check)
        {
            return check.NoComposition && check.NoDialog && check.FocusVerified && check.DesktopExclusive &&
                (!check.BackgroundActivation || (check.BackgroundAllowed && check.Idle >= TimeSpan.FromSeconds(30)));
        }

        public Operation TryBegin(Stamp target, Guid intent, Verification host, Verification connector)
        {
            var first = host == null ? null : host.Copy();
            var second = connector == null ? null : connector.Copy();
            return Run(() =>
            {
                Session session = Current(target);
                if (session == null || intent == Guid.Empty || session.Intent != intent ||
                    (session.State != Stage.Countdown && session.State != Stage.Confirmed) ||
                    session.Record.Unsettled != null || session.Record.Closed) return null;
                if (host == connector || first == null || second == null || !Bound(first, session) || !Bound(second, session)
                    || first.TailPosition != second.TailPosition)
                {
                    session.Invalidate("身份、授权、草稿或绑定核验失败", true);
                    return null;
                }
                bool managed = session.Source == Authority.Managed;
                if (now < session.Due) return null;
                if (!Available(first) || !Available(second) || sessions.Values.Any(other =>
                    other.Record.Unsettled != null && other.Record.Unsettled.Status == Stage.Submitting))
                {
                    if (!managed) session.Invalidate("桌面不可用，请重新确认", true);
                    return null;
                }
                Preview visible = session.Visible;
                if (first.ExactReadback != visible.Body || second.ExactReadback != visible.Body)
                {
                    session.Invalidate("原文回读不一致", true);
                    return null;
                }
                var review = Policy.Review(session.Turn, session.Final, target.Group, now, forbidden);
                if (review.Level == Risk.Block || review.Level > visible.Review.Level)
                {
                    session.Invalidate(review.Reason, true);
                    if (review.Level != Risk.Block) Freeze(session, review.Reason);
                    return null;
                }
                if (managed && (!session.Eligible || session.End <= now || review.Level != Risk.Routine ||
                    Limited(session) || sessions.Values.Any(other => other.State == Stage.Confirmed))) return null;
                DateTime expires = managed && session.End < visible.ExpiresUtc ? session.End : visible.ExpiresUtc;
                var operation = new Operation { Id = intent, Source = session.Source, Target = target,
                    SourcePosition = session.Record.SourcePosition,
                    ApprovedUtc = session.Approved, ExpiresUtc = expires, Digest = visible.Digest,
                    TailPosition = first.TailPosition, Status = Stage.Submitting, StartedUtc = now };
                session.Record.History.Add(operation);
                if (managed) session.Count++;
                session.Invalidate("等待同会话新增本人回显", false);
                session.Record.Status = Stage.Submitting;
                dirty = true;
                return operation.Copy();
            });
        }

        private void Finish(Session session, Operation operation, Stage status)
        {
            operation.Status = session.State = session.Record.Status = status;
            operation.FinishedUtc = now;
            dirty = true;
            if (status == Stage.Echoed)
            {
                session.Record.Close(operation.Target, operation.SourcePosition);
                session.Record.Items.RemoveAll(item => item.SourcePosition == operation.SourcePosition &&
                    item.Target.Matches(operation.Target));
                session.Reason = "界面已回显，不代表送达";
            }
            else
            {
                session.End = default(DateTime);
                session.Reason = status == Stage.Failed ? "明确失败，需本人核查" : "结果未知，禁止重试";
                notices.Add(new Notice(operation.Id, false));
            }
        }

        public bool ObserveEcho(Echo echo)
        {
            return Run(() =>
            {
                Session session;
                if (echo.Target == null || !sessions.TryGetValue(echo.Target.Chat, out session)) return false;
                Operation operation = session.Record.Unsettled;
                if (operation == null || operation.Status != Stage.Submitting || operation.Id != echo.Operation ||
                    !operation.Target.Matches(echo.Target) || echo.Position <= operation.TailPosition || !echo.FromSelf ||
                    echo.Body == null || Vault.Hash(echo.Body) != operation.Digest) return false;
                if (echo.Kind == EchoKind.FailureMarker) Finish(session, operation, Stage.Failed);
                else if (echo.Kind == EchoKind.NewSelfBubble) Finish(session, operation, Stage.Echoed);
                else return false;
                return true;
            });
        }

        public bool VerifyNotSent(Stamp target, Guid operationId)
        {
            return Run(() =>
            {
                Session session;
                if (paused.HasValue || !sessions.TryGetValue(target.Chat, out session)) return false;
                Operation operation = session.Record.Unsettled;
                if (operation == null || operation.Id != operationId || operation.Status == Stage.Submitting ||
                    !target.Matches(operation.Target)) return false;
                operation.VerifiedNotSent = dirty = true;
                session.Invalidate("本人已核实未发，须重新预览和确认", true);
                session.Record.Status = session.State;
                session.Turn = null;
                return true;
            });
        }
    }
}
