using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IMHelper.Privacy;
using Microsoft.Win32;

namespace IMHelper.App
{
    internal sealed partial class DesktopHost : IPrivacyRevoker
    {
        private readonly bool testing;
        private PrivacyCoordinator privacy;
        private DateTime privacyDue;
        private bool processingPrivacy, privacyFailed, releaseFailed, quitPending;
        private string privacyNotice;
        private const string PrivacyName = "隐私清理";
        private Func<IWin32Window, string, bool> askPrivacy = (owner, message) =>
            MessageBox.Show(owner, message, "确认撤权并清理？", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private void PowerChanged(object sender, PowerModeChangedEventArgs args)
        {
            if (args.Mode == PowerModes.Resume && !Console.IsDisposed && Console.IsHandleCreated)
                Console.BeginInvoke(new Action(() => privacyDue = DateTime.MinValue));
        }

        private bool EnsurePrivacy()
        {
            if (privacyFailed) { PrivacyFault(); return false; }
            if (privacy == null)
            {
                try
                {
                    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (String.IsNullOrWhiteSpace(local)) throw new InvalidOperationException();
                    var registry = new PrivacyRegistry();
                    modules.BindPrivacy(registry);
                    OpenPrivacy(Path.Combine(local, "IM-Helper", "Privacy"), registry);
                }
                catch (Exception error) { PrivacyFault(error); return false; }
            }
            if (DateTime.UtcNow < privacyDue) return true;
            RecoverPrivacy(true);
            return false;
        }

        private void OpenPrivacy(string root, PrivacyRegistry registry)
        {
            privacy = new PrivacyCoordinator(root, Path.Combine(Audit.Root, "logs"), this, registry);
            modules.Pages.Add(PrivacyName, CreatePrivacyPage);
        }

        private void PrivacyFault(Exception error = null, [System.Runtime.CompilerServices.CallerMemberName] string stage = "")
        {
            if (error != null) Audit.Write("privacy_failure stage=" + stage + " type=" + error.GetType().Name +
                " method=" + (error.TargetSite == null ? "unknown" : error.TargetSite.Name));
            privacyFailed = true;
            Pause();
            Console.Status.Text = "隐私账本不可用，已全部暂停。请核查本机存储，禁止更换空目录继续。";
        }

        private async void RecoverPrivacy(bool resumeStart = false)
        {
            processingPrivacy = true;
            var mode = Console.Mode.SelectedIndex;
            string account = Console.Account.Text, contact = Console.Contact.Text;
            bool group = Console.Group.Checked;
            if (resumeStart)
            {
                Console.Status.Text = "正在恢复本机隐私清理进度…";
                Console.Picking(true);
            }
            try
            {
                privacyDue = DateTime.UtcNow.AddMinutes(1);
                await Task.Run(() => privacy.Recover());
            }
            catch (Exception error) { PrivacyFault(error); }
            finally { FinishPrivacy(); }
            if (!resumeStart || privacyFailed || exiting || locked || stop.WaitOne(0)) return;
            bool stillRequested = !Console.Mode.Enabled;
            Console.Picking(false);
            if (stillRequested && mode == Console.Mode.SelectedIndex && account == Console.Account.Text &&
                contact == Console.Contact.Text && group == Console.Group.Checked) Guard(Start);
        }

        private void FinishPrivacy()
        {
            processingPrivacy = false;
            if (quitPending) Quit();
        }

        private static PrivacyTarget Exact(DesktopScope value, string plugin)
        {
            return value.Group ? PrivacyTarget.ForGroup(plugin, value.Account, value.Contact) :
                PrivacyTarget.ForSession(plugin, value.Account, value.Contact);
        }

        private void Protect(DesktopScope value)
        {
            value.Protect(plugin => {
                if (privacyFailed || value.Stop.IsCancellationRequested) return new CancellationToken(true);
                try { return privacy.AccessToken(Exact(value, plugin)); }
                catch (Exception) { return new CancellationToken(true); }
            });
            value.RequestPrivacyCleanup = (plugin, verify) => {
                if (Console.InvokeRequired || value != scope || processingPrivacy || verify == null) return;
                RequestPrivacy(value, plugin, verify, 0);
            };
        }

        bool IPrivacyRevoker.RevokeAndCancel(PrivacyTarget target)
        {
            if (target == null || target.Synthetic || Console.IsDisposed || !Console.IsHandleCreated) return false;
            bool cleared = (bool)Console.Invoke(new Func<bool>(() => ClearMatching(target)));
            return modules.DrainPrivacy(target) && cleared;
        }

        private bool ClearMatching(PrivacyTarget target)
        {
            if (exiting || privacyFailed) return false;
            var bound = scope;
            if (bound != null)
            {
                if (!DiagnosticPage.Allowed(bound)) return false;
                if (bound.VerifiedPlugin == null) return false;
                if (!target.Covers(Exact(bound, bound.VerifiedPlugin))) return !releaseFailed;
                Pause();
            }
            return !releaseFailed && modules.Gate.Idle && observer == null && session == null &&
                Pane.Current == null && Pane.Body.Text.Length == 0 && (bound == null || bound.Stop.IsCancellationRequested);
        }

        private bool Live(DesktopScope value, DesktopTurn turn)
        {
            if (scope != value || turn == null || turn.Scope != value || !turn.Verified) return false;
            if (workspaces != null) return workspaces.Current(turn);
            return Pane.Current == turn &&
                observer != null && active != null && active.Identity == turn.Identity && active.Generation == turn.Generation &&
                active.Window == turn.Window && observer.Current == active && observer.Recheck(active);
        }

        private PrivacyPage CreatePrivacyPage(DesktopScope value)
        {
            if (!DiagnosticPage.Allowed(value) || value != scope) throw new InvalidOperationException();
            var page = new PrivacyPage(value);
            page.Request.Click += delegate {
                var turn = workspaces == null ? Pane.Current : workspaces.Selected;
                RequestPrivacy(value, value.VerifiedPlugin, () => Live(value, turn), page.Kind.SelectedIndex);
            };
            page.Query.Click += delegate { QueryPrivacy(value, page, false); };
            page.RefreshLocal.Click += delegate { QueryPrivacy(value, page, true); };
            return page;
        }

        private async void QueryPrivacy(DesktopScope value, PrivacyPage page, bool refresh)
        {
            if (processingPrivacy || scope != value || !DiagnosticPage.Allowed(value)) return;
            PrivacyTarget target;
            try { target = PrivacyPage.Target(Exact(value, page.Plugin.Text), page.Kind.SelectedIndex); }
            catch (Exception) { page.Details.Text = "请提供完整、准确的票据范围。"; return; }
            processingPrivacy = true;
            page.Enabled = false;
            try
            {
                var text = await Task.Run(() => {
                    var ticket = privacy.GetTicket(target);
                    if (ticket == null) return "未找到该精确范围的票据。手填编号不能用于删除。";
                    if (refresh && ticket.Revocation == CleanupState.Verified) ticket = privacy.RefreshCloud(target);
                    return PrivacyPage.Report(ticket);
                });
                if (scope == value && !page.IsDisposed) page.Details.Text = text;
            }
            catch (Exception error) { PrivacyFault(error); }
            finally { if (!page.IsDisposed) page.Enabled = true; FinishPrivacy(); }
        }

        private bool CurrentProof(DesktopScope value, string plugin, Func<bool> verify)
        {
            try
            {
                return ranges.Count == 0 && !exiting && !quitPending && !locked && !stop.WaitOne(0) && scope == value &&
                    DiagnosticPage.Allowed(value) && value.CanAccess(plugin) && verify() && scope == value &&
                    !value.Stop.IsCancellationRequested;
            }
            catch (Exception) { return false; }
        }

        private async void RequestPrivacy(DesktopScope value, string plugin, Func<bool> verify, int kind)
        {
            if (processingPrivacy || scope != value) return;
            if (ranges.Count != 0) { Console.Status.Text = privacyNotice = "请先停用附加范围，再申请清理。"; return; }
            if (!CurrentProof(value, plugin, verify))
            { Console.Status.Text = privacyNotice = "无法复核精确归属，未清理。请核对档案或查询已有票据。"; return; }
            processingPrivacy = true;
            try
            {
                var target = PrivacyPage.Target(Exact(value, plugin), kind);
                var draft = privacy.RequestCleanup(target);
                var integration = await Task.Run(() => privacy.GetIntegration(target));
                bool yes = CurrentProof(value, plugin, verify) && askPrivacy(Console, PrivacyPage.Prompt(target, integration)) &&
                    CurrentProof(value, plugin, verify);
                if (!yes)
                {
                    try { privacy.ConfirmCleanup(draft.Id, target, false); }
                    catch (OperationCanceledException) { Console.Status.Text = privacyNotice = "已取消或凭证失效，未清理。"; }
                    return;
                }
                Pause();
                Console.Status.Text = "已暂停，正在核验撤销及各模块进度…";
                var ticket = await Task.Run(() => privacy.ConfirmCleanup(draft.Id, target, true));
                if (Console.InvokeRequired) Console.Invoke(new Action<CleanupTicket>(ShowTicket), ticket);
                else ShowTicket(ticket);
            }
            catch (Exception error) { PrivacyFault(error); }
            finally { FinishPrivacy(); }
        }

        private void ShowTicket(CleanupTicket ticket)
        {
            if (quitPending || locked || exiting || !Console.Visible) return;
            Console.Status.Text = "已暂停。清理以票据为准，未核验项不代表已完成。";
            var report = new TabPage("清理票据") { BackColor = System.Drawing.Color.White };
            report.Controls.Add(PrivacyPage.ReportBox(PrivacyPage.Report(ticket)));
            Console.Tabs.TabPages.Add(report); Console.Tabs.SelectedTab = report;
        }
    }
}
