using System;
using System.Globalization;
using System.Runtime.Serialization;
using System.Threading;

namespace IMHelper.Replies
{
    [DataContract]
    public sealed class ReplyUsage
    {
        [DataMember] public string Day { get; private set; }
        [DataMember] public decimal DailyYuan { get; private set; }
        [DataMember] public decimal MonthlyYuan { get; private set; }
        [DataMember] public decimal DailyReservedYuan { get; private set; }
        [DataMember] public decimal MonthlyReservedYuan { get; private set; }
        [DataMember] public long MonthlyInputTokens { get; private set; }
        [DataMember] public long MonthlyOutputTokens { get; private set; }

        internal static ReplyUsage Current(ReplyStore.State state)
        {
            string today = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var usage = state.Usage;
            if (usage == null || !SameMonth(usage.Day, today)) usage = new ReplyUsage();
            if (usage.Day != today)
            {
                usage.Day = today;
                usage.DailyYuan = usage.DailyReservedYuan = 0;
            }
            state.Usage = usage;
            return usage;
        }

        private static bool SameMonth(string left, string right)
        {
            return string.CompareOrdinal(left, 0, right, 0, 6) == 0;
        }

        internal bool Allows(ReplySettings settings, decimal estimate)
        {
            return !(DailyYuan + DailyReservedYuan + estimate > settings.DailyLimitYuan ||
                MonthlyYuan + MonthlyReservedYuan + estimate > settings.MonthlyLimitYuan);
        }

        internal void Reserve(decimal estimate)
        {
            DailyReservedYuan += estimate;
            MonthlyReservedYuan += estimate;
        }

        internal void Settle(string day, decimal estimate, int input, int output, decimal amount)
        {
            if (!SameMonth(day, Day)) return;
            MonthlyReservedYuan -= estimate;
            MonthlyYuan += amount;
            MonthlyInputTokens += input;
            MonthlyOutputTokens += output;
            if (day == Day)
            {
                DailyReservedYuan -= estimate;
                DailyYuan += amount;
            }
        }
    }

    public sealed class ReplyPreview
    {
        internal ReplyPreview() { }
        internal Guid Revision { get; set; }
        internal CancellationToken Revoked { get; set; }
        internal ReplyEvidence[] Sources { get; set; }
        internal int Used;
        public ReplyStatus Status { get; internal set; }
        public ReplySettings Settings { get; internal set; }
        public ReplyUsage Usage { get; internal set; }
        public ReplyData Data { get; internal set; }
        public string Payload { get; internal set; }
        public int EstimatedInputTokens { get; internal set; }
        public decimal EstimatedYuan { get; internal set; }
    }

    public sealed partial class CloudReplyService
    {
        private readonly ReplyStore store;

        public CloudReplyService(ReplyStore store) : this(store, ReplyHttp.PostAsync) { }

        internal CloudReplyService(ReplyStore store, ReplyPost post)
        {
            if (store == null) throw new ArgumentNullException("store");
            this.store = store;
            this.post = post;
        }

        internal bool ConfigurationCurrent(Guid revision) { return store.Read().Revision == revision; }

        public ReplyPreview Preview(ReplyContext context)
        {
            ReplyStore.State state;
            try { state = store.ForPreview(); }
            catch (Exception) { return new ReplyPreview { Status = ReplyStatus.StorageError }; }
            if (state.Settings == null) return new ReplyPreview { Status = ReplyStatus.NotConfigured };
            var plan = new ReplyPreview {
                Revision = state.Revision, Revoked = state.Revoked, Settings = state.Settings, Usage = ReplyUsage.Current(state)
            };
            try
            {
                ReplyPrompt.Build(plan, context, state);
                plan.Status = plan.Usage.Allows(state.Settings, plan.EstimatedYuan) ? ReplyStatus.Ready : ReplyStatus.BudgetExceeded;
            }
            catch (ArgumentException) { plan.Status = ReplyStatus.InvalidContext; }
            catch (InvalidOperationException) { plan.Status = ReplyStatus.Sensitive; }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { plan.Status = ReplyStatus.Sensitive; }
            return plan;
        }
    }
}
