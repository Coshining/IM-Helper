using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal sealed class ReplyPane : UserControl
    {
        internal readonly Label Title = Ui.Label("", 520);
        internal readonly Label Incoming = Ui.Label("", 520);
        internal readonly Label Basis = Ui.Label("", 520);
        internal readonly Label Feedback = Ui.Label("", 520);
        internal readonly Label Limit = Ui.Label("", 520);
        internal readonly TextBox Body = new TextBox { Multiline = true, AcceptsReturn = true, Width = 460,
            Height = 94, ScrollBars = ScrollBars.Vertical, AccessibleName = "回复正文" };
        internal readonly Button Copy = Ui.Button("复制正文", true);
        internal readonly Button Alternate = Ui.Button("换一条");
        internal readonly Button Generate = Ui.Button("生成建议");
        internal readonly Button Pause = Ui.Button("全部暂停");
        internal readonly ComboBox Tone = new ComboBox { Width = 96, MaxLength = 100, AccessibleName = "语气或约束" };
        internal readonly Dictionary<DesktopAction, Button> Commands = new Dictionary<DesktopAction, Button>();
        internal string Buffer { get; private set; }
        internal DesktopTurn Current { get; private set; }
        private readonly DesktopModules modules;
        private readonly FlowLayoutPanel list;
        private CancellationTokenSource lifetime;
        private Func<bool> validate;
        private Suggestions choices;
        private bool busy, second, updating, ownsRound;
        private readonly System.Windows.Forms.Timer merge = new System.Windows.Forms.Timer { Interval = 50 };
        private readonly Func<long> milliseconds;
        private readonly bool manualClock;
        private long firstArrival, due;
        private bool scheduled;

        internal ReplyPane(DesktopModules modules, Func<long> clock = null)
        {
            this.modules = modules;
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            manualClock = clock != null;
            milliseconds = clock ?? (() => elapsed.ElapsedMilliseconds);
            merge.Tick += delegate { PreviewDue(); };
            Font = new Font("Microsoft YaHei UI", 9.5f);
            BackColor = Color.White;
            Title.Font = new Font(Font.FontFamily, 12, FontStyle.Bold);
            Feedback.ForeColor = Ui.Green;
            Limit.ForeColor = Color.SaddleBrown;
            Tone.Items.AddRange(new object[] { "自然", "更短", "委婉", "直接" }); Tone.SelectedIndex = 0;
            list = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, Padding = new Padding(10) };
            Controls.Add(list);
            list.Controls.AddRange(new Control[] { Pause, Title, Incoming, Ui.Row(Tone, Generate, Alternate),
                Body, Ui.Row(Copy, Command(DesktopAction.Confirm, "确认发送")), Feedback, Limit, Basis,
                Ui.Row(Command(DesktopAction.Approve, "批准本条"), Command(DesktopAction.Reject, "拒绝接管"),
                    Command(DesktopAction.Defer, "暂不处理")),
                Ui.Row(Command(DesktopAction.Manage, "托管 30 分钟"), Command(DesktopAction.TakeOver, "立即接管")),
                Ui.Label("仅托管新问候和致谢，倒计时 5 秒内可接管。", 250) });
            list.SizeChanged += delegate {
                int width = Math.Max(220, Math.Min(600, list.ClientSize.Width - 48));
                Body.Width = width;
                foreach (var label in new[] { Title, Incoming, Feedback, Basis, Limit }) label.MaximumSize = new Size(width, 0);
            };
            Alternate.Click += delegate { if (Check(Current)) { second = !second; Fill(); } };
            Generate.Click += delegate { GenerateNow(); };
            Body.TextChanged += delegate {
                if (updating || Current == null) return;
                StopMerge();
                if (modules.Actions != null && modules.Actions.Managed > 0)
                {
                    modules.Actions.Invalidate(Current);
                    Feedback.Text = "已手动编辑，停止托管。";
                }
                RefreshButtons();
            };
            Copy.Click += delegate {
                if (!Check(Current)) return;
                try
                {
                    if (Current.Scope.Synthetic) Buffer = Body.Text;
                    else Clipboard.SetText(Body.Text);
                    Feedback.Text = Current.Scope.Synthetic ? "已复制到演练缓冲区，未触碰剪贴板。" : "已复制正文，未发送。";
                }
                catch (Exception) { Feedback.Text = "复制失败，请稍后重新核对正文。"; }
            };
            Reset(false);
        }

        private Button Command(DesktopAction action, string label)
        {
            var button = Ui.Button(label);
            button.Click += delegate { Execute(action); };
            Commands.Add(action, button);
            return button;
        }

        internal void Reset(bool successor)
        {
            StopMerge();
            var old = Current;
            Current = null;
            if (lifetime != null) { lifetime.Cancel(); lifetime.Dispose(); lifetime = null; }
            if (!successor && old != null && modules.Actions != null) modules.Actions.Invalidate(old);
            validate = null; choices = null; Buffer = null;
            busy = second = ownsRound = false;
            Title.Text = "等待核对当前会话";
            Body.Clear(); Body.ClearUndo(); Incoming.Text = Feedback.Text = Basis.Text = Limit.Text = "";
            Commands[DesktopAction.Confirm].Text = "确认发送";
            Tone.SelectedIndex = -1;
            Tone.Text = String.Empty;
            Tone.SelectedIndex = 0;
            RefreshButtons();
        }

        internal void Bind(DesktopScope scope, ObservedChat chat, Func<bool> recheck, bool successor)
        {
            bool extend = successor && scheduled;
            Reset(successor);
            if (chat == null || scope.Stop.IsCancellationRequested || !recheck() ||
                (chat.Identity != null && !scope.BindPlugin(chat.Identity))) return;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop,
                chat.Identity == null ? CancellationToken.None : chat.Identity.Revoked,
                chat.Identity == null ? CancellationToken.None : scope.PrivacyToken(chat.Identity.Plugin));
            if (lifetime.IsCancellationRequested) { Reset(false); return; }
            var turn = new DesktopTurn(scope, chat.Window, chat.Generation, chat.View, lifetime.Token, chat.Baseline)
                { Identity = chat.Identity };
            Current = turn; validate = recheck;
            bool demo = scope.Synthetic;
            Title.Text = (demo ? "演练" : turn.Verified ? "已核验" : "只读 · 身份待确认") + "  /  " +
                scope.Account + "  /  " + chat.View.Title + (scope.Group ? "（群）" : "");
            var last = chat.View.Rows.LastOrDefault();
            Incoming.Text = DateTime.Now.ToString("HH:mm:ss") + "  ·  " + (last == null ? "暂无消息" :
                (last.Own ? "本人：" : "来信：") + last.Text);
            Commands[DesktopAction.Confirm].Text = (demo ? "演练确认给 " : "确认发送给 ") + chat.View.Title;
            ownsRound = demo || modules.Publish(turn);
            if (Current != turn || turn.Stop.IsCancellationRequested) return;
            if (last != null && !last.Own)
            {
                if (demo || !ownsRound || chat.Baseline) Local(last.Text);
                else
                {
                    long now = milliseconds();
                    if (!extend) firstArrival = now;
                    due = Math.Min(now + 1500, firstArrival + 5000);
                    scheduled = true;
                    if (!manualClock) merge.Start();
                    Feedback.Text = "正在合并连续来信，稍后仅在本机生成预览。";
                }
            }
            var feed = modules.Actions as IDecisionFeed;
            if (feed != null && ownsRound && last != null)
                feed.Incoming(turn, () => Valid(turn), message => { if (Current == turn) Feedback.Text = message; });
            RefreshButtons();
        }

        private void StopMerge()
        {
            scheduled = false;
            merge.Stop();
        }

        internal async void PreviewDue()
        {
            if (!scheduled || milliseconds() < due) return;
            StopMerge();
            var turn = Current;
            if (busy || !Check(turn) || !ownsRound) return;
            busy = true; RefreshButtons();
            try
            {
                var local = modules.Replies as ILocalDesktopSuggestions;
                if (local == null) Local(turn.View.Rows.Last().Text);
                else
                {
                    var result = await local.PreviewLocalAsync(turn, Tone.Text);
                    if (!Check(turn)) return;
                    if (result == null || String.IsNullOrWhiteSpace(result.First)) throw new InvalidOperationException();
                    choices = result; second = false; Fill();
                }
                Feedback.Text = "本机预览，未上传、未发送。";
            }
            catch (Exception) { if (turn == Current) Feedback.Text = "本机预览不可用，请手动核对。"; }
            finally { if (turn == Current) { busy = false; RefreshButtons(); } }
        }

        private void Local(string text)
        {
            if (Current.Scope.Synthetic && text.Contains("周六") && text.Contains("开") &&
                !text.Contains("订金") && !text.Contains("留位") && !text.Contains("退款"))
                choices = new Suggestions("周六开门，上午十点到下午五点。", "周六营业时间是 10:00 至 17:00。",
                    "虚构门店 · 营业表 v1 / 周六", "仅演练");
            else if (text.Contains("订金") || text.Contains("退款"))
                choices = new Suggestions("我先核实一下留位和退款规则。", "我查清相关规则再回复你。", "缺少有效条款", "需本人决定，不能承诺");
            else if (text == "你好" || text == "谢谢")
                choices = text == "你好" ? new Suggestions("你好！", "您好，请问有什么可以帮您？", "本机模板", "问候") :
                    new Suggestions("不客气！", "不用客气。", "本机模板", "致谢");
            else choices = new Suggestions("能再补充一点具体情况吗？", "请问你指的是哪一项？", "本机澄清模板", "缺乏依据，请核实");
            Fill();
        }

        private void Fill()
        {
            updating = true;
            Body.Text = second ? choices.Second : choices.First;
            Basis.Text = (second ? "备选" : "推荐") + "  ·  " + choices.Basis + "\n风险：" + choices.Risk;
            updating = false;
            RefreshButtons();
        }

        private bool Valid(DesktopTurn turn)
        {
            return turn != null && Current == turn && !turn.Stop.IsCancellationRequested && validate() &&
                (turn.Identity == null || turn.Verified) &&
                (!ownsRound || turn.Scope.Synthetic || modules.OwnsPosition(turn));
        }

        private bool Check(DesktopTurn turn)
        {
            if (Valid(turn)) return true;
            if (turn == Current) { Reset(false); Feedback.Text = "会话已变化，旧操作已失效。"; }
            return false;
        }

        private void RefreshButtons()
        {
            var turn = Current;
            bool ready = turn != null && !turn.Stop.IsCancellationRequested && !busy;
            Body.ReadOnly = !ready;
            Copy.Enabled = ready && !String.IsNullOrWhiteSpace(Body.Text) && Body.Text.IndexOf('\0') < 0;
            Alternate.Enabled = ready && choices != null && !String.IsNullOrWhiteSpace(choices.Second);
            Generate.Enabled = ready && ownsRound && modules.Replies != null && (turn.Scope.Synthetic || turn.Verified);
            Limit.Text = "";
            foreach (var pair in Commands)
            {
                string reason = !ready ? "" : modules.Actions == null ? "审批与发送模块未接入。" :
                    !turn.Scope.Synthetic && !turn.Verified ? "身份未核验，仅本地预览；不出机、不发送。" :
                    !ownsRound ? "缺少可核验的消息位置或本轮已由其他窗口处理，仅供本机预览。" :
                    modules.Actions.BlockReason(turn, pair.Key);
                bool needsBody = pair.Key == DesktopAction.Approve || pair.Key == DesktopAction.Confirm;
                pair.Value.Enabled = ready && String.IsNullOrEmpty(reason) && (!needsBody || Copy.Enabled);
                if (!String.IsNullOrEmpty(reason)) Limit.Text = reason;
            }
        }

        private async void GenerateNow()
        {
            var turn = Current;
            if (busy || !ownsRound || !Check(turn)) return;
            StopMerge();
            busy = true; RefreshButtons(); Feedback.Text = "正在生成，暂不可提交…";
            try
            {
                if (turn.Scope.Synthetic)
                {
                    Local(turn.View.Rows.Last().Text);
                    second = Tone.Text == "更短" || Tone.Text == "直接";
                }
                else
                {
                    var result = await modules.Replies.GenerateAsync(turn, Tone.Text, this);
                    if (!Check(turn)) return;
                    choices = result; second = false;
                }
                Fill(); Feedback.Text = "请核对建议和依据。";
            }
            catch (Exception) { if (turn == Current) Feedback.Text = "生成失败，请检查授权和费用。"; }
            finally { if (turn == Current) { busy = false; RefreshButtons(); } }
        }

        private async void Execute(DesktopAction action)
        {
            var turn = Current;
            if (busy || !ownsRound || !Check(turn)) return;
            if (action != DesktopAction.Manage) StopMerge();
            string body = Body.Text;
            busy = true; RefreshButtons();
            try
            {
                var result = await modules.Actions.ExecuteAsync(turn, action, body, () => Valid(turn) && Body.Text == body);
                if (Check(turn)) Feedback.Text = String.IsNullOrEmpty(result) ? "未获得结果，请人工核查。" : result;
            }
            catch (Exception) { if (turn == Current) Feedback.Text = "操作异常，请核查结果，勿重复提交。"; }
            finally { if (turn == Current) { busy = false; RefreshButtons(); } }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (Current != null) Reset(false);
                merge.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
