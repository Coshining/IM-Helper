using System;
using System.IO;

namespace IMHelper.Decisions
{
    public sealed partial class DecisionEngine
    {
        internal string OwnerPlugin(string chat, bool group)
        {
            lock (sync)
            {
                Session session;
                return sessions.TryGetValue(chat, out session) && session.Target.Group == group
                    ? session.Record.SourcePlugin : null;
            }
        }

        internal bool RevokeDraft(string plugin, string chat, bool group)
        {
            lock (sync)
            {
                Session session;
                if (vault.Closed) return false;
                if (!sessions.TryGetValue(chat, out session)) return true;
                if (session.Target.Group != group || session.Record.SourcePlugin != plugin) return false;
                session.Invalidate("已撤销会话访问", true);
                session.Turn = null;
                session.Revoked = true;
                return session.Intent == Guid.Empty && session.Visible == null && session.Final == null &&
                    session.End == default(DateTime) && session.Source == Authority.None;
            }
        }

        internal TResult Maintain<TResult>(string chat, Func<Ledger, TResult> visit, bool clean)
        {
            lock (sync)
            {
                if (vault.Closed) throw new ObjectDisposedException("DecisionEngine");
                Session session;
                if (clean && sessions.TryGetValue(chat, out session) && !session.Revoked &&
                    (session.Turn != null || session.Visible != null || session.Intent != Guid.Empty || session.End != default(DateTime)))
                    throw new InvalidOperationException("请先撤销旧操作");
                Ledger disk = vault.ReadDisk();
                if (disk.Account != vault.Data.Account) throw new InvalidDataException();
                TResult result = visit(disk);
                if (clean && sessions.TryGetValue(chat, out session))
                {
                    Cursor snapshot;
                    if (!disk.Chats.TryGetValue(chat, out snapshot) || snapshot.Items.Count != 0 ||
                        !session.Target.Matches(snapshot.Latest) || session.Record.SourcePlugin != snapshot.SourcePlugin)
                        throw new InvalidDataException("本地会话版本不一致");
                    session.Record.Items.Clear();
                    vault.Save();
                }
                return result;
            }
        }
    }
}
