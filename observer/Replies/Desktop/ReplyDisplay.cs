#if IMHELPER_APP
using System.Linq;
using IMHelper.App;

namespace IMHelper.Replies
{
    internal static class ReplyDisplay
    {
        internal static Suggestions Empty(string reason) { return new Suggestions("", "", "", reason); }

        internal static string Reason(ReplyStatus status)
        {
            switch (status)
            {
                case ReplyStatus.NotConfigured: return "请先在“模型与费用”中配置云服务。";
                case ReplyStatus.InvalidContext: return "近期消息、画像或证据不完整或过长，请核对来源。";
                case ReplyStatus.Sensitive: return "检测到敏感信息，已留在本机。";
                case ReplyStatus.StorageError: return "本机配置或费用账本不可用，请核对。";
                case ReplyStatus.Denied: return "未获本次联网授权，未提交。";
                case ReplyStatus.BudgetExceeded: return "生成预算不足，请核对日限额、月限额及预留费用。";
                case ReplyStatus.Stale: return "消息、身份或配置已变化，请重新生成。";
                case ReplyStatus.Cancelled: return "本轮生成已取消。";
                case ReplyStatus.Timeout: return "云端生成超时，请人工处理。";
                case ReplyStatus.NetworkError: return "网络请求失败，未自动重试。";
                case ReplyStatus.ProviderError: return "服务商拒绝请求，请核对模型、密钥和额度。";
                case ReplyStatus.InvalidResponse: return "模型回复或引用格式不合格，已丢弃。";
                default: return "无法生成建议。";
            }
        }

        internal static Suggestions Show(ReplyResult result)
        {
            string cost = result.ChargeYuan.HasValue ? "服务商回报用量（Token）：输入 " + result.InputTokens +
                "，输出 " + result.OutputTokens + "；本地估算 " + ReplyConsent.Yuan(result.ChargeYuan) : "";
            if (result.ReservedYuan > 0)
                cost += (result.ChargeYuan.HasValue ? "；" : "未收到可核实用量，") + "待核预留 " + ReplyConsent.Yuan(result.ReservedYuan);
            if (cost.Length != 0) cost += "；账单未核销。";
            if (result.Status != ReplyStatus.Success)
                return Empty(Reason(result.Status) + (result.HttpStatus >= 300 ? " HTTP " + result.HttpStatus + " " : "") + cost);
            if (result.Decision == ReplyDecision.Block) return Empty("已阻断：" + result.Risk + "。" + cost);
            string decision = result.Decision == ReplyDecision.Human ? "需本人决定" :
                result.Decision == ReplyDecision.Clarify ? "需要澄清" : "仅供参考";
            string basis = result.Judgment + "\n" + result.Basis + string.Concat(result.Citations.Select(source =>
                "\n" + source.Name + " · " + source.Version + " · " + source.Location + "：" + source.Quote)) + "\n" + cost;
            return new Suggestions(result.Candidates[result.RecommendedIndex].Body, result.Candidates[1 - result.RecommendedIndex].Body,
                basis, decision + "：" + result.Risk + "\n下一步：" + result.Next);
        }
    }
}
#endif
