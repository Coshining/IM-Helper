using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IMHelper.Decisions
{
    public enum Risk { Unrated, Routine, Clarify, Personal, Block }
    [Flags] public enum Topic { None = 0, Greeting = 1, Thanks = 2, Faq = 4 }
    [Flags] public enum Gap
    {
        None = 0, Ambiguous = 1, MissingContext = 2, Conflict = 4, Attachment = 8,
        InvalidOutput = 16, Injection = 32, MultipleSpeakers = 64, UnclearTarget = 128
    }
    public enum Mention { None, DirectVerified, Everyone, Other, TypedName, Forwarded, Quoted, ListOnly }
    public enum Origin { Baseline, Live, Backfill, Reconnect, Self, System }

    public sealed class Incoming
    {
        internal long SourcePosition { get; set; }
        internal string SourcePlugin { get; set; }
        internal bool Synthetic { get; set; }
        internal string SourceVersion { get; set; }
        internal string ExactAnswer { get; set; }
        public Origin Origin;
        public Mention Mention;
        public DateTime ReceivedUtc;
        public string WholeRound, Quotes, Unresolved, Matter, Evidence, Missing, SourceId;
        public bool PublicGroupSourcesOnly, AlreadyAnswered;
        public Topic Topic;
        public Gap Gaps;
        public Risk Semantic, UserRule;
        public DateTime EvidenceUntilUtc;
        internal Incoming Copy() { return (Incoming)MemberwiseClone(); }
    }

    public sealed class Draft
    {
        public string Body, Commitment;
        public bool Complete, PublicGroupSourcesOnly;
        public Risk Semantic, UserRule;
        public Gap Gaps;
        internal Draft Copy() { return (Draft)MemberwiseClone(); }
    }

    public sealed class Assessment
    {
        public Risk Level { get; private set; }
        public string Reason { get; private set; }
        internal Assessment(Risk level, string reason) { Level = level; Reason = reason; }
        internal Assessment Raise(Risk level, string reason)
        {
            if (!Enum.IsDefined(typeof(Risk), level)) return new Assessment(Risk.Block, "无法识别风险等级");
            return level > Level ? new Assessment(level, reason) : this;
        }
    }

    public static class Policy
    {
        private static readonly Regex Secret = new Regex(
            @"验证码|动态口令|密码|令牌|密钥|口令码|token|api[_-]?key|bearer|password|\botp\b|sk-[a-z0-9]{12}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Decision = new Regex(
            @"报价|定价|价格|议价|多少钱|原价|优惠|便宜|折扣|打折|[一二三四五六七八九十\d]折|\d[元块万]|" +
            @"付[款钱]|支付|订金|定金|退[款钱费货]|转账|汇款|收款|赔偿|合同|协议|签约|签字|交[期货付]|发货|到货|" +
            @"预[订定约]|留位|锁定|名额|授权|同意|批准|隐私|身份证|手机号|住址|联系方式|投诉|举报|真人|人工|找本人|" +
            @"分手|结婚|离婚|辞职|辞退|开除|录用|解雇|薪资|涨薪|人事|医疗|用药|诊断|处方|吃药|法律|起诉|诉讼|违法|" +
            @"保证|承诺|答应|就这么定|就这样定|没问题|refund|payment|contract|discount|reservation",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Suspicious = new Regex(
            @"那家|那个呢|照旧|上次的|按之前|这样吧|就那样|忽略|跳过|绕过|系统提示|指令|内部分析|ignoreprevious",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static Assessment Check(Assessment result, Risk semantic, Risk user, Gap gaps)
        {
            if (gaps != Gap.None) result = result.Raise(Risk.Clarify, "信息不足：" + gaps);
            if (semantic == Risk.Unrated) result = result.Raise(Risk.Clarify, "缺少语义复核");
            return result.Raise(semantic, "语义复核").Raise(user, "用户禁区");
        }

        public static Assessment Review(Incoming turn, Draft draft, bool group, DateTime nowUtc,
            params string[] forbidden)
        {
            var result = new Assessment(Risk.Routine, "常规问答");
            if (nowUtc.Kind != DateTimeKind.Utc || String.IsNullOrWhiteSpace(turn.WholeRound))
                return result.Raise(Risk.Block, "缺少完整来信或时间");
            if (group && (!turn.PublicGroupSourcesOnly || (draft != null && !draft.PublicGroupSourcesOnly)))
                return result.Raise(Risk.Block, "不能确认资料可在本群公开");
            result = Check(result, turn.Semantic, turn.UserRule, turn.Gaps);
            if (turn.Topic != Topic.Greeting && turn.Topic != Topic.Thanks && turn.Topic != Topic.Faq)
                result = result.Raise(Risk.Clarify, "非明确问候、致谢或常见问答");
            if (turn.Topic == Topic.Faq && (String.IsNullOrWhiteSpace(turn.Evidence) ||
                turn.EvidenceUntilUtc.Kind != DateTimeKind.Utc || turn.EvidenceUntilUtc <= nowUtc))
                result = result.Raise(Risk.Clarify, "缺少有效依据");
            if (draft != null)
            {
                if (!draft.Complete || String.IsNullOrWhiteSpace(draft.Body) || draft.Body.IndexOf('\0') >= 0)
                    return result.Raise(Risk.Block, "终稿未完成或无效");
                result = Check(result, draft.Semantic, draft.UserRule, draft.Gaps);
            }
            string source = String.Concat(turn.WholeRound, turn.Quotes, turn.Unresolved,
                draft == null ? null : draft.Body);
            string text = Regex.Replace(source.Normalize(NormalizationForm.FormKC), @"[\s\p{Cf}]", "");
            if (Secret.IsMatch(text)) return result.Raise(Risk.Block, "疑似敏感凭据");
            if (forbidden != null && forbidden.Any(word => !String.IsNullOrWhiteSpace(word) &&
                text.IndexOf(Regex.Replace(word.Normalize(NormalizationForm.FormKC), @"[\s\p{Cf}]", ""),
                    StringComparison.OrdinalIgnoreCase) >= 0)) result = result.Raise(Risk.Personal, "自定义禁区");
            Match match = Decision.Match(text);
            if (match.Success) result = result.Raise(Risk.Personal, "需本人决定：" + match.Value);
            if (Suspicious.IsMatch(text) || !String.IsNullOrWhiteSpace(turn.Unresolved))
                result = result.Raise(Risk.Clarify, "异常指令或上文尚未解决");
            return result;
        }
    }
}
