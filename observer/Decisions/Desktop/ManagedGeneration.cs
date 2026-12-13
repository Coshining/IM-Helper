#if IMHELPER_APP
using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed partial class DesktopAdapter
    {
        private bool FinalEvidence(DesktopTurn turn, string body)
        {
            var evidence = modules.Replies as IManagedReplyEvidence;
            return evidence != null && evidence.RecheckManaged(turn, body);
        }

        private bool Authorized(DesktopTurn turn, WriteContext data, string body = null)
        {
            var consent = modules.Replies as IManagedReplyConsent;
            var evidence = modules.Replies as IManagedReplyEvidence;
            if (consent == null || evidence == null || !Live(turn) || !modules.OwnsPosition(turn) ||
                !consent.IsManagedCurrent(turn) || (body != null && !evidence.RecheckManaged(turn, body))) return false;
            WriteContext fresh = Inspect(turn);
            if (Validate(turn, fresh) != null || !data.Target.Matches(fresh.Target) ||
                !fresh.Continuous || !fresh.DetectsIntervention || fresh.Round.AlreadyAnswered) return false;
            Incoming round = ClassifyRound(turn, fresh);
            return round.Origin == Origin.Live && round.Topic == data.Round.Topic &&
                round.WholeRound == data.Round.WholeRound && round.Quotes == data.Round.Quotes &&
                round.Unresolved == data.Round.Unresolved && round.SourceId == data.Round.SourceId &&
                round.SourceVersion == data.Round.SourceVersion && round.ExactAnswer == data.Round.ExactAnswer &&
                round.Evidence == data.Round.Evidence && round.EvidenceUntilUtc == data.Round.EvidenceUntilUtc &&
                (!data.Target.Group || round.Mention == Mention.DirectVerified) &&
                Policy.Review(round, null, data.Target.Group, clock.UtcNow).Level == Risk.Routine;
        }

        private void HandOff(DesktopTurn turn, string reason)
        {
            if (turn != current || engine == null) return;
            if (engine.RequireReview(context.Target, reason)) RefreshCounts();
            if (publish != null) publish(reason + "，请本人处理");
        }

        private static bool Supported(Incoming round, Suggestions result)
        {
            if (result == null || String.IsNullOrWhiteSpace(result.First) || String.IsNullOrWhiteSpace(result.Basis) ||
                String.IsNullOrWhiteSpace(result.Risk) || Regex.IsMatch(result.Risk, "阻断|禁止|需本人|需[要]?澄清|异常|超时|失效")) return false;
            if (round.Topic == Topic.Faq)
                return !String.IsNullOrWhiteSpace(round.SourceId) && result.First == round.ExactAnswer &&
                    round.Evidence.Contains(result.First);
            string text = result.First.Trim();
            return round.Topic == Topic.Greeting
                ? Regex.IsMatch(text, @"^(你好|您好|早上好|下午好|晚上好|嗨)[呀啊！!，,。~～ ]*(很高兴见到你|请问有什么可以帮您|有什么可以帮你|今天过得怎么样)?[呢呀啊？?！!。~～ ]*$")
                : round.Topic == Topic.Thanks && Regex.IsMatch(text, @"^(不客气|不用谢|不用客气|别客气|没事|很高兴能帮到你)[啦呀啊！!。~～ ]*$");
        }

        private async void GenerateManaged(DesktopTurn turn, WriteContext data)
        {
            Interlocked.Increment(ref generating);
            try
            {
                var provider = modules.Replies as IManagedReplies;
                if (provider == null || !Authorized(turn, data)) { HandOff(turn, "未获托管生成授权"); return; }
                using (var request = CancellationTokenSource.CreateLinkedTokenSource(active.Token))
                {
                    var input = new DesktopTurn(turn.Scope, turn.Window, turn.Generation, turn.View, request.Token,
                        turn.Baseline) { Identity = turn.Identity };
                    var deadline = Task.Delay(TimeSpan.FromSeconds(15), request.Token);
                    var task = provider.GenerateManagedAsync(input);
                    if (await Task.WhenAny(task, deadline) != task)
                    {
                        request.Cancel();
                        HandOff(turn, "托管生成超时或取消");
                        return;
                    }
                    Suggestions result = await task;
                    if (turn != current || request.IsCancellationRequested || !engine.CanGenerate(data.Target)) return;
                    if (provider != modules.Replies || !Supported(data.Round, result) || !Authorized(turn, data, result.First))
                    {
                        HandOff(turn, "托管结果缺少可靠依据或授权");
                        return;
                    }
                    var final = new Draft { Body = result.First, Complete = true, Semantic = Risk.Routine,
                        PublicGroupSourcesOnly = data.Round.PublicGroupSourcesOnly };
                    var preview = engine.Present(data.Target, final);
                    if (preview == null || preview.Review.Level != Risk.Routine) { RefreshCounts(); return; }
                    Pulse();
                }
            }
            catch (Exception)
            {
                if (turn != current) return;
                try { HandOff(turn, "托管生成失败"); } catch (Exception) { Pause(); }
            }
            finally { Interlocked.Decrement(ref generating); }
        }
    }
}
#endif
