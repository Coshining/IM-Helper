#if IMHELPER_APP
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.App;
using IMHelper.Extensions.V1;

namespace IMHelper.Extensions
{
    internal sealed class SidebarObserver : IDesktopObserver
    {
        private readonly DesktopScope scope;
        private readonly CancellationTokenSource session;
        private readonly CancellationToken stop;
        private readonly object sync = new object();
        private ObservedChat current;
        private DateTime expires;
        private string binding, signature;
        private int generation;
        private GrantLease lease;
        private CancellationTokenRegistration privacyStop;
        private readonly ReadOnlyTurns turns;
        private Publisher trusted;
        private CancellationTokenSource validity;

#if SDK_TRUST
        internal SidebarObserver(DesktopScope scope, ReadOnlyTurns turns, Publisher publisher)
        {
            this.scope = scope; this.turns = turns; trusted = publisher;
            session = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop);
            stop = session.Token;
        }

        internal void Replay(Observation item) { Update(item); }
#endif

        internal static bool Confirm(IWin32Window owner, Package package, string action)
        {
            string text = (package.IsProgram ? "将执行本机程序，进程隔离不是安全沙箱，程序可使用你的本机权限。" : "将使用 UIA 读取目标可见控件。") +
                "\n请确认已核实来源、平台许可和此版本，只读观察目标应用所有匹配窗口。\n" + package.Target + " / " + package.Id + " v" +
                package.Version + "\n" + package.Folder + "\n" + package.Digest + "\n" + action;
            return MessageBox.Show(owner, text, "本机只读授权", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        internal SidebarObserver(DesktopScope scope, PluginGrants grants, ReadOnlyTurns turns)
        {
            this.turns = turns;
            this.scope = scope;
            session = CancellationTokenSource.CreateLinkedTokenSource(scope.Stop);
            stop = session.Token;
            if (scope.Synthetic || stop.IsCancellationRequested) return;
            try
            {
                var catalog = Catalog.ForAccount(scope.Account);
                if (!catalog.Ids.Any()) throw new InvalidDataException("请在本地工具 → IM 插件先试读并登记一个版本。");
                using (var dialog = new OpenFileDialog { Filter = "选择已登记包的清单|manifest.toml", RestoreDirectory = true })
                {
                    if (dialog.ShowDialog() != DialogResult.OK || stop.IsCancellationRequested) return;
                    var item = new Package(Path.GetDirectoryName(dialog.FileName));
                    if (!catalog.Ids.Contains(item.Id) || catalog.Load(item.Id, false).Digest != item.Digest)
                        throw new InvalidDataException("该版本未登记，请重新试读。");
                    var package = catalog.Load(item.Id, false);
                    var privacy = scope.PrivacyToken(package.Id);
                    privacy.ThrowIfCancellationRequested();
                    var approval = new GrantScope(package.Id);
                    var last = grants.Read(approval);
                    var hint = last == null ? "未缓存插件审批。" : last.Digest == package.Digest ? "仍须重新确认。" : "插件摘要已更改。";
                    if (package.Digest != item.Digest || !Confirm(null, package, hint + "\n仅将匹配档案和会话的观察传给侧栏，持续至暂停？") ||
                        stop.IsCancellationRequested || !scope.CanAccess(package.Id)) return;
                    var candidate = Publisher.Find(package);
                    if (candidate != null && Confirm(null, package, "额外授权本次验证应用签名、账号、会话和顺序？核验后可按已有授权使用建议与记忆。拒绝则仅预览，不授予发送。"))
                        trusted = candidate;
                    if (stop.IsCancellationRequested || !scope.CanAccess(package.Id)) return;
                    lease = grants.Bind(new GrantScope(package.Id, scope.Account, scope.Contact, scope.Group), Revoke);
                    privacyStop = privacy.Register(Revoke);
                    stop.ThrowIfCancellationRequested();
                    lease.Commit(() => grants.Remember(approval, package.Digest));
                    Audit.Write("plugin_approved actor=local policy=sidebar-v1 digest=" + package.Digest.Substring(0, 12));
                    Task.Run(() => Monitor(package), stop);
                }
            }
            catch (Exception error)
            {
                if (!stop.IsCancellationRequested) MessageBox.Show(error is InvalidDataException ? error.Message : "无法核验此包。", "未开始观察");
            }
        }

        private void Monitor(Package package)
        {
            try
            {
                using (var source = ObservationFactory.Start(package, package.Digest, new[] { "read" }, stop, trusted))
                do
                {
                    var matches = source.Read(stop).Where(item => item.Chat.account == scope.Account &&
                        item.Chat.conversation == scope.Contact && item.Chat.group == scope.Group).ToArray();
                    Update(scope.CanAccess(package.Id) && matches.Length == 1 ? matches[0] : null);
                } while (!stop.WaitHandle.WaitOne(650));
            }
            catch (Exception error)
            {
                if (!stop.IsCancellationRequested) Audit.Write("plugin_stopped v=1 type=" + error.GetType().Name);
            }
            finally { Update(null); }
        }

        private void Invalidate()
        {
            current = null;
            if (validity == null) return;
            validity.Cancel(); validity.Dispose(); validity = null;
        }

        private void Update(Observation item)
        {
            var chat = item == null ? null : item.Chat;
            var proof = item == null ? null : item.Proof;
            lock (sync)
            {
                if (stop.IsCancellationRequested || chat == null || chat.account != scope.Account ||
                    chat.conversation != scope.Contact || chat.group != scope.Group || chat.messages.Length == 0 ||
                    chat.messages.Last().direction != "other" || String.IsNullOrWhiteSpace(chat.title))
                {
                    Invalidate(); binding = null; signature = null;
                    return;
                }
                var key = Codec.Encode(chat.binding);
                var hash = Package.Hash(Codec.Utf8.GetBytes(Codec.Encode(chat.messages) + Codec.Encode(chat.title)));
                if (proof != null) hash += ":" + proof.Position;
                bool changed = binding != key || expires <= DateTime.UtcNow || (validity != null && validity.IsCancellationRequested);
                if (changed) generation++;
                if (changed || hash != signature)
                {
                    var rows = chat.messages.Where(row => row.direction == "self" || row.direction == "other")
                        .Select(row => new Bubble(row.direction == "self", row.text)).ToArray();
                    Invalidate();
                    VerifiedIdentity identity = null;
                    if (!scope.Synthetic && trusted != null && proof != null && ReferenceEquals(proof.Chat, chat) &&
                        !proof.Lost.IsCancellationRequested && scope.CanAccess(trusted.Plugin))
                    {
                        validity = CancellationTokenSource.CreateLinkedTokenSource(stop, proof.Lost);
                        var token = validity.Token;
                        identity = turns.Issue(trusted.Plugin, proof, generation, token,
                            () => !token.IsCancellationRequested && DateTime.UtcNow < expires);
                    }
                    current = new ObservedChat(new Snapshot(chat.title, rows), identity == null ? IntPtr.Zero : proof.Handle,
                        generation, changed || chat.phase != "live", identity);
                }
                binding = key; signature = hash; expires = DateTime.UtcNow.AddSeconds(2);
                if (validity != null && !validity.IsCancellationRequested) validity.CancelAfter(2000);
            }
        }

        public ObservedChat Current
        {
            get { lock (sync) return !stop.IsCancellationRequested && DateTime.UtcNow < expires &&
                (validity == null || !validity.IsCancellationRequested) ? current : null; }
        }

        public bool Recheck(ObservedChat chat) { return chat != null && chat == Current; }
        private void Revoke() { session.Cancel(); Update(null); }
        public void Dispose()
        {
            privacyStop.Dispose();
            if (lease != null) lease.Dispose();
            Revoke(); session.Dispose();
        }
    }
}
#endif
