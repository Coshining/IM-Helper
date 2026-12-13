#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Decisions;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        internal DecisionRouter DecisionsRouter { get; private set; }
        partial void RegisterDecisions()
        {
            var router = new DecisionRouter(this);
            DecisionsRouter = router;
            ManagedRound = turn => turn == null ? null : router.For(turn.Scope).Prove(turn);
            Actions = router;
            Pages.Add("审批与托管", scope => new DecisionPanel(router.For(scope), scope));
        }
    }

    internal sealed partial class DesktopAdapter : IDesktopActions, IDecisionFeed
    {
        private readonly DesktopModules modules;
        private readonly string root;
        private readonly IClock clock;
        private readonly Func<DesktopScope, DecisionEngine> shared;
        private DecisionEngine engine;
        private DesktopScope scope;
        private DesktopTurn current;
        private WriteContext context;
        private Action<string> publish;
        private Func<bool> recheck;
        private CancellationTokenSource active;
        private long sequence;
        private volatile bool submitting;
        private volatile bool revoked;
        internal event Action Cleared;
        internal DesktopScope BoundScope { get { return scope; } }
        internal string BoundPlugin
        {
            get { return scope == null ? null : engine.OwnerPlugin(scope.Contact, scope.Group); }
        }

        internal bool RevokeForCleanup(string plugin)
        {
            if (scope == null || engine == null || BoundPlugin != plugin) return false;
            revoked = true;
            current = null; context = null; recheck = null; publish = null;
            Pending = Managed = 0;
            Cancel();
            return engine.RevokeDraft(plugin, scope.Contact, scope.Group) && active == null && !submitting &&
                Interlocked.CompareExchange(ref generating, 0, 0) == 0;
        }
        private int generating;
        internal bool Accessible
        {
            get
            {
                if (revoked || scope == null || scope.Stop.IsCancellationRequested) return false;
                string plugin = BoundPlugin ?? scope.VerifiedPlugin;
                return scope.Synthetic || (!String.IsNullOrWhiteSpace(plugin) && scope.CanAccess(plugin));
            }
        }
        private System.Windows.Forms.Timer timer;
        private NotifyIcon notification;
        public int Pending { get; private set; }
        public int Managed { get; private set; }

        internal DesktopAdapter(DesktopModules modules, string directory = null, IClock clock = null,
            Func<DesktopScope, DecisionEngine> shared = null)
        {
            this.modules = modules;
            this.shared = shared;
            this.clock = clock ?? new SystemClock();
            root = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "IM-Helper", "Decisions");
        }

        internal void Open(DesktopScope value)
        {
            if (revoked || value.Stop.IsCancellationRequested) throw new OperationCanceledException();
            if (engine != null && scope.Account == value.Account && scope.Contact == value.Contact &&
                scope.Group == value.Group && scope.Synthetic == value.Synthetic && !scope.Stop.IsCancellationRequested) return;
            Pause();
            string path = value.Synthetic ? Path.Combine(root, "demo") : Path.Combine(root, "accounts");
            engine = shared == null ? new DecisionEngine(path, value.Account, clock) : shared(value);
            scope = value;
            if (value.Synthetic)
            {
                var previous = engine.Read(value.Contact);
                sequence = previous == null ? 0 : previous.Target.Round;
            }
            engine.Notification += Notify;
            RefreshCounts();
            if (Application.MessageLoop)
            {
                timer = new System.Windows.Forms.Timer { Interval = 500 };
                timer.Tick += delegate { Pulse(); };
                timer.Start();
            }
        }

        private static Topic Classify(string message)
        {
            string clean = (message ?? "").Trim(' ', '！', '!', '。', '～', '~', '呀', '啊');
            if (clean == "你好" || clean == "您好" || clean == "早上好") return Topic.Greeting;
            return clean == "谢谢" || clean == "感谢" ? Topic.Thanks : Topic.None;
        }

        private WriteContext Synthetic(DesktopTurn turn)
        {
            var rows = turn.View.Rows;
            string whole = String.Join("\n", rows.Reverse().TakeWhile(row => !row.Own).Reverse().Select(row => row.Text));
            long number = ++sequence;
            return new WriteContext {
                Target = new Stamp(turn.Scope.Account, turn.Scope.Contact, number, number, 1, 1, 1, turn.Scope.Group,
                    turn.Scope.Group ? "虚构成员" : null),
                Round = new Incoming { WholeRound = whole, ReceivedUtc = clock.UtcNow, Semantic = Risk.Routine,
                    SourcePlugin = DecisionRouter.DrillPlugin, Synthetic = true,
                    Origin = rows.Last().Own ? Origin.Self : turn.Baseline ? Origin.Baseline : Origin.Live,
                    Topic = Classify(whole), PublicGroupSourcesOnly = true },
                IdentityVerified = true, Authorized = true, DetectsIntervention = true, Continuous = true
            };
        }

        private static string Validate(DesktopTurn turn, WriteContext data)
        {
            if (turn == null || turn.Stop.IsCancellationRequested || turn.Scope.Stop.IsCancellationRequested ||
                turn.View == null || turn.View.Rows.Length == 0) return "当前会话已失效或缺少来信";
            if (turn.Scope.Synthetic) return null;
            if (!turn.Verified || data == null || !data.IdentityVerified || data.Target == null || data.Round == null)
                return "请先核验账号和联系人，识别预览不能代发";
            var key = data.Target;
            var identity = turn.Identity;
            if (!turn.Scope.CanAccess(identity.Plugin)) return "会话访问已撤销";
            if (identity.SourcePosition <= 0) return "缺少可核验的消息位置";
            if (key.Account != identity.Account || key.Chat != identity.Contact || key.Group != identity.Group ||
                key.Binding != identity.Binding || key.Round != identity.Round || key.Context != identity.Revision ||
                key.Speaker != identity.Speaker) return "账号、对象或轮次已变更";
            if (!data.Authorized || !data.W3 || !data.W4) return "未获写入授权或 W3/W4 未通过";
            if (key.Group && (!data.W7 || String.IsNullOrWhiteSpace(key.Speaker))) return "群成员未核实或 W7 未通过";
            return null;
        }

        private WriteContext Inspect(DesktopTurn turn)
        {
            if (turn.Scope.Synthetic) return current == turn ? context : null;
            if (!turn.Verified || modules.WriteDriver == null) return null;
            return modules.WriteDriver.Inspect(turn);
        }

        public string BlockReason(DesktopTurn turn, DesktopAction action)
        {
            if (revoked || turn == null || !Enum.IsDefined(typeof(DesktopAction), action)) return "没有可用会话";
            if (turn != current) return "旧操作已失效，请核对当前会话";
            if (action == DesktopAction.TakeOver) return null;
            return CheckTurn(turn, action);
        }

        private string CheckTurn(DesktopTurn turn, DesktopAction action)
        {
            try
            {
                var check = Inspect(turn);
                string problem = Validate(turn, check);
                if (problem != null) return problem;
                if (current != null && current != turn && turn.Scope.Synthetic && !current.Stop.IsCancellationRequested &&
                    turn.Window != current.Window && turn.Generation <= current.Generation) return "本轮已由另一窗口处理";
                if (action == DesktopAction.Manage && check != null && (!check.Continuous || !check.DetectsIntervention))
                    return "无法持续观察或不能检测人工接管";
                if (submitting) return "有提交正在核查，请勿重复操作";
                return null;
            }
            catch (Exception) { return "无法核验发送条件"; }
        }

        public void Incoming(DesktopTurn turn, Func<bool> verify, Action<string> status)
        {
            if (revoked) return;
            try
            {
                if (turn == null || verify == null || !verify() || CheckTurn(turn, DesktopAction.TakeOver) != null)
                {
                    if (current != null && (turn == current || current.Stop.IsCancellationRequested)) Invalidate(current);
                    return;
                }
                if (turn == current) { recheck = verify; if (status != null) publish = status; return; }
                long position = turn.Scope.Synthetic ? 0 : turn.Identity.SourcePosition;
                Open(turn.Scope);
                if (position > 0 && !engine.AcceptsPosition(scope.Contact, turn.Identity.Plugin, position)) return;
                Cancel();
                var data = scope.Synthetic ? Synthetic(turn) : Inspect(turn);
                if (Validate(turn, data) != null) { Pause(); return; }
                data = data.Copy();
                data.Round = turn.Scope.Synthetic ? data.Round.Copy() : ClassifyRound(turn, data);
                if (position > 0)
                {
                    data.Round.SourcePosition = position;
                    data.Round.SourcePlugin = turn.Identity.Plugin;
                }
                if (turn.Baseline && data.Round.Origin == Origin.Live) data.Round.Origin = Origin.Baseline;
                current = turn; context = data; recheck = verify; publish = status;
                active = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop, turn.Stop,
                    scope.Synthetic ? CancellationToken.None : turn.Scope.PrivacyToken(turn.Identity.Plugin),
                    turn.Identity == null ? CancellationToken.None : turn.Identity.Revoked);
                if (revoked || active.IsCancellationRequested) { Cancel(); return; }
                bool observed = engine.Observe(data.Target, data.Round);
                RefreshCounts();
                if (!observed || Managed == 0 || turn.Baseline || data.Round.Origin != Origin.Live) return;
                if (scope.Group && data.Round.Mention != Mention.DirectVerified) return;
                if (!engine.CanGenerate(data.Target)) return;
                if (!scope.Synthetic) { GenerateManaged(turn, data); return; }
                if (data.Round.Topic != Classify(data.Round.WholeRound) || data.Round.Topic == Topic.None) return;
                string text = data.Round.Topic == Topic.Thanks ? "不客气！" : "你好！";
                engine.Present(data.Target, new Draft { Body = text, Complete = true, Semantic = Risk.Routine,
                    PublicGroupSourcesOnly = true });
                Pulse();
            }
            catch (Exception) { Pause(); if (status != null) status("会话复核失败，已暂停"); }
        }

        private void RefreshCounts()
        {
            int prior = Managed;
            Pending = Items().Length;
            var state = engine.Read(scope.Contact);
            Managed = state != null && state.ManagedUntilUtc > clock.UtcNow ? 1 : 0;
            if (prior > 0 && Managed == 0) RevokeGrant(current);
        }

        internal Pending[] Items()
        {
            return engine == null || !Accessible ? new Pending[0] : engine.Inbox()
                .Where(item => item.Target.Chat == scope.Contact && item.Target.Group == scope.Group).ToArray();
        }

        private void Cancel()
        {
            var old = Interlocked.Exchange(ref active, null);
            if (old != null) { try { old.Cancel(); } finally { old.Dispose(); } }
        }

        public void Invalidate(DesktopTurn turn)
        {
            if (current == null || current != turn) return;
            Cancel();
            RevokeGrant(turn);
            engine.Interrupt(context.Target, Intervention.Switch);
            current = null; context = null; publish = null; recheck = null;
            Managed = 0;
        }

        public void Pause()
        {
            RevokeGrant(current);
            if (timer != null) { timer.Dispose(); timer = null; }
            if (notification != null) { notification.Dispose(); notification = null; }
            if (engine != null)
            {
                engine.Notification -= Notify;
                if (shared == null) engine.Dispose();
                else if (current != null) engine.Interrupt(context.Target, Intervention.ObservationLost);
                engine = null;
            }
            scope = null; current = null; context = null; publish = null; recheck = null;
            Pending = Managed = 0;
            Cancel();
        }
    }
}
#endif
