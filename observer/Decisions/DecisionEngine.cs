using System;
using System.Collections.Generic;
using System.Linq;

namespace IMHelper.Decisions
{
    public sealed partial class DecisionEngine : IDisposable
    {
        private sealed class Session
        {
            internal readonly Cursor Record;
            internal Stamp Target { get { return Record.Latest; } }
            internal Incoming Turn;
            internal Draft Final;
            internal Preview Visible;
            internal Stage State;
            internal string Reason;
            internal DateTime Start, End, Due, Approved;
            internal int Count;
            internal Topic Allowed;
            internal bool Eligible, Personal, Revoked;
            internal Guid Intent;
            internal Authority Source;
            internal Session(Cursor record) { Record = record; State = record.Status; }

            internal void Invalidate(string reason, bool stop)
            {
                Visible = null; Final = null; Intent = Guid.Empty; Due = default(DateTime);
                Source = Authority.None; Eligible = false; Reason = reason;
                if (stop) End = default(DateTime);
                State = Record.Unsettled == null ? Stage.Cancelled : Record.Unsettled.Status;
            }
        }

        private readonly object sync = new object();
        private readonly Vault vault;
        private readonly IClock clock;
        private readonly string[] forbidden;
        private readonly Dictionary<string, Session> sessions = new Dictionary<string, Session>();
        private readonly List<Notice> notices = new List<Notice>();
        private DateTime now;
        private Pause? paused;
        private bool dirty;
        public event Action<Notice> Notification;

        public DecisionEngine(string directory, string account, IClock clock, params string[] forbidden)
        {
            this.clock = clock;
            this.forbidden = forbidden == null ? new string[0] : forbidden.ToArray();
            now = clock.UtcNow;
            if (now.Kind != DateTimeKind.Utc) throw new ArgumentException("需要 UTC 时钟");
            vault = new Vault(directory, account, now);
            foreach (var pair in vault.Data.Chats) sessions.Add(pair.Key, new Session(pair.Value));
        }

        private TResult Run<TResult>(Func<TResult> action)
        {
            TResult result;
            Notice[] batch;
            lock (sync)
            {
                if (vault.Closed) throw new ObjectDisposedException("DecisionEngine");
                DateTime current = clock.UtcNow;
                if (current.Kind != DateTimeKind.Utc || current < now)
                {
                    Stop(Pause.Global);
                    throw new InvalidOperationException("时钟异常，已停止");
                }
                now = current;
                Sweep();
                result = action();
                if (dirty) vault.Save();
                dirty = false;
                batch = notices.ToArray(); notices.Clear();
            }
            var notify = Notification;
            if (notify != null)
                foreach (var notice in batch)
                    foreach (Action<Notice> listener in notify.GetInvocationList())
                        try { listener(notice); } catch (Exception) { /* 待办已持久化 */ }
            return result;
        }

        private void Sweep()
        {
            foreach (Session session in sessions.Values)
            {
                var active = session.Record.Unsettled;
                if (active != null && active.Status == Stage.Submitting && now >= active.StartedUtc.AddSeconds(10))
                {
                    Finish(session, active, Stage.Unknown);
                }
                if (session.End != default(DateTime) && now >= session.End)
                {
                    session.End = default(DateTime);
                    if (session.Eligible) session.Invalidate("托管到期", true);
                }
                if (session.State == Stage.Countdown && now >= session.Due.AddSeconds(60))
                    Freeze(session, "等待安全桌面超时");
                if (session.Visible != null && now >= session.Visible.ExpiresUtc)
                    session.Invalidate("预览已过期，需重新核对", false);
                if (paused.HasValue || session.Revoked) continue;
                foreach (Pending item in session.Record.Items)
                {
                    if (item.Reminded || now < item.CreatedUtc.AddMinutes(5)) continue;
                    item.Reminded = dirty = true;
                    notices.Add(new Notice(item.Id, true));
                }
            }
        }

        public void Tick() { Run(() => true); }
        private void Stop(Pause reason)
        {
            paused = reason;
            foreach (var session in sessions.Values)
            {
                session.Invalidate("已暂停：" + reason, true);
                session.Turn = null;
            }
        }

        public void StopAll(Pause reason) { lock (sync) Stop(reason); }
        public void Resume() { lock (sync) paused = null; }
        public void Dispose() { lock (sync) { Stop(Pause.Exit); vault.Dispose(); } }

        public Snapshot Read(string chat)
        {
            return Run(() =>
            {
                Session session;
                if (paused.HasValue || !sessions.TryGetValue(chat, out session) || session.Revoked) return null;
                return new Snapshot { Target = session.Target, Status = session.State, Reason = session.Reason,
                    Preview = session.Visible, DueUtc = session.Due, Intent = session.Intent, ManagedUntilUtc = session.End };
            });
        }

        public Pending[] Inbox()
        {
            return Run(() => paused.HasValue ? new Pending[0] : sessions.Values.Where(session => !session.Revoked).SelectMany(session => session.Record.Items)
                .Select(item => item.Copy()).ToArray());
        }

        public Operation[] History(string chat)
        {
            return Run(() => paused.HasValue || !sessions.ContainsKey(chat) ? new Operation[0] :
                sessions[chat].Record.History.Select(operation => operation.Copy()).ToArray());
        }

        private Session Current(Stamp target)
        {
            Session session;
            return !paused.HasValue && sessions.TryGetValue(target.Chat, out session) && !session.Revoked && session.Target.Matches(target)
                ? session : null;
        }

        private void Freeze(Session session, string reason)
        {
            session.End = default(DateTime); session.Eligible = false; session.Reason = reason;
            session.Intent = Guid.Empty; session.Due = default(DateTime); session.Source = Authority.None;
            session.State = session.Visible == null ? Stage.Drafting : Stage.Preview;
            session.Personal = true;
            Incoming turn = session.Turn;
            var items = session.Record.Items;
            Pending item = items.Find(entry => entry.Matter == turn.Matter);
            if (item == null)
            {
                item = new Pending { Id = Guid.NewGuid(), CreatedUtc = now, Matter = turn.Matter,
                    OwnerPlugin = turn.SourcePlugin, OwnerSynthetic = turn.Synthetic,
                    InitialRound = session.Target.Round, SourceId = turn.SourceId, InitialTrigger = turn.WholeRound,
                    Question = Question(turn, reason), Reason = reason };
                items.Add(item);
                notices.Add(new Notice(item.Id, false));
            }
            if (item.Target != null && item.Target.Round != session.Target.Round) item.PreviousRound = item.Target.Round;
            item.Target = session.Target; item.SourcePosition = session.Record.SourcePosition;
            item.Revision++; item.UpdatedUtc = now;
            item.Trigger = String.Join("\n", new[] { turn.WholeRound, turn.Quotes, turn.Unresolved }
                .Where(value => !String.IsNullOrEmpty(value)));
            if (!String.IsNullOrWhiteSpace(turn.Evidence)) item.Evidence = turn.Evidence;
            if (String.IsNullOrWhiteSpace(item.Evidence)) item.Evidence = "第 " + item.InitialRound + " 轮原句：" +
                item.InitialTrigger + "（未提供可核实的外部条款）";
            item.Missing = turn.Missing ?? "请核实适用依据和本人意愿";
            item.Suggested = session.Final == null ? null : session.Final.Body;
            item.Commitment = session.Final == null ? null : session.Final.Commitment;
            dirty = true;
        }

        private static string Question(Incoming turn, string reason)
        {
            string text = turn.WholeRound + turn.Unresolved + turn.Quotes;
            if (text.Contains("留位") || text.Contains("名额") || text.Contains("订金")) return "是否留位、订金能否退还？";
            if (text.Contains("折") || text.Contains("报价")) return "是否接受相关价格或折扣？";
            return "请决定是否回复及如何处理：" + reason;
        }

        public bool RevokeSource(string chat, string sourceId)
        {
            return Run(() =>
            {
                Session session;
                if (!sessions.TryGetValue(chat, out session) || String.IsNullOrWhiteSpace(sourceId)) return false;
                if ((session.Turn == null || session.Turn.SourceId != sourceId) &&
                    !session.Record.Items.Any(item => item.SourceId == sourceId)) return false;
                session.Invalidate("原来源已撤销，请重新核对", true);
                session.Turn = null;
                session.Record.Items.RemoveAll(item => item.SourceId == sourceId);
                session.Record.Close(session.Target, session.Record.SourcePosition);
                dirty = true;
                return true;
            });
        }

        public bool Resolve(Pending item, Choice choice)
        {
            return Run(() =>
            {
                Session session;
                if (paused.HasValue || !Enum.IsDefined(typeof(Choice), choice) ||
                    !sessions.TryGetValue(item.Target.Chat, out session) || session.Revoked) return false;
                var found = session.Record.Items.Find(entry => entry.Id == item.Id && entry.Revision == item.Revision);
                if (found == null) return false;
                session.Invalidate("本人接管", true);
                if (choice == Choice.Defer) return true;
                session.Record.Items.Remove(found);
                if (choice == Choice.AlreadyHandled && session.Record.Unsettled == null)
                {
                    session.Record.Close(found.Target, found.SourcePosition);
                    if (session.Record.Closed) session.Record.Status = session.State = Stage.Handled;
                }
                dirty = true;
                return true;
            });
        }

        public bool Interrupt(Stamp target, Intervention reason)
        {
            return Run(() =>
            {
                Session session = Current(target);
                if (session == null) return false;
                session.Invalidate("操作已中止：" + reason, true);
                session.Turn = null;
                if (reason == Intervention.Replied && session.Record.Unsettled == null)
                {
                    session.Record.Close(target, session.Record.SourcePosition);
                    session.Record.Items.RemoveAll(item => item.Target.Matches(target));
                    session.Record.Status = session.State = Stage.Handled;
                    dirty = true;
                }
                return true;
            });
        }
    }
}
