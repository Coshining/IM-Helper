#if APP_CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopHost
    {
        private static void AssertPrivacy(bool valid, string name)
        {
            if (valid) return;
            Audit.Write("privacy_check_failed id=" + name);
            throw new InvalidOperationException();
        }

        private void WaitPrivacy()
        {
            var elapsed = Stopwatch.StartNew();
            while (processingPrivacy && elapsed.ElapsedMilliseconds < 4500)
            { Application.DoEvents(); Thread.Sleep(2); }
            AssertPrivacy(!processingPrivacy && !privacyFailed, "async");
        }

        private PrivacyPage OpenCheckPage()
        {
            Console.Mode.SelectedIndex = 1;
            Console.Account.Text = "offline"; Console.Contact.Text = "fixture";
            Console.Start.PerformClick();
            Console.Tabs.SelectedTab = Console.Tabs.TabPages.Cast<TabPage>().Single(tab => tab.Text == PrivacyName);
            return (PrivacyPage)Console.Tabs.SelectedTab.Controls[0];
        }

        internal static void CheckPrivacy(EventWaitHandle stop)
        {
            var directory = Path.Combine(Audit.Root, "priv");
            AssertPrivacy(!Directory.Exists(directory), "fresh");
            var target = PrivacyTarget.ForSession("fixture", "offline", "fixture");
            var registry = new PrivacyRegistry();
            int calls = 0;
            var modules = new DesktopModules();
            foreach (PrivacyModule module in Enum.GetValues(typeof(PrivacyModule)))
                modules.RegisterPrivacyDrain(module, exact => { Interlocked.Increment(ref calls); return exact.SameAs(target); });
            using (var host = new DesktopHost(stop, modules, true))
            {
                host.OpenPrivacy(directory, registry);
                host.RecoverPrivacy(); host.WaitPrivacy();
                var page = host.OpenCheckPage();
                var value = host.scope;
                var token = value.PrivacyToken("fixture");
                var other = value.PrivacyToken("other");
                int prompts = 0;
                host.askPrivacy = (owner, message) => { prompts++; return false; };
                page.Plugin.Text = "fixture"; page.Request.PerformClick();
                AssertPrivacy(prompts == 0 && calls == 0 && !token.IsCancellationRequested, "no-input-proof");
                value.RequestPrivacyCleanup("fixture", () => true); host.WaitPrivacy();
                AssertPrivacy(prompts == 1 && calls == 0 && host.privacy.GetTicket(target) == null, "denied");
                bool selected = true;
                host.askPrivacy = (owner, message) => { selected = false; return true; };
                value.RequestPrivacyCleanup("fixture", () => selected); host.WaitPrivacy();
                AssertPrivacy(!selected && calls == 0 && !token.IsCancellationRequested, "stale");
                host.askPrivacy = (owner, message) => message.Contains("不可逆") && message.Contains("fixture");
                value.RequestPrivacyCleanup("fixture", () => true); host.WaitPrivacy();
                var ticket = host.privacy.GetTicket(target);
                AssertPrivacy(ticket != null && !ticket.LocalCompletedUtc.HasValue && ticket.Revocation == CleanupState.Verified &&
                    calls == 8 && token.IsCancellationRequested && !other.IsCancellationRequested && value.Stop.IsCancellationRequested &&
                    host.Console.Tabs.SelectedTab.Text == "清理票据" && page.IsDisposed, "ticket");
                AssertPrivacy(!host.privacy.CanAccess(target) && host.privacy.CanAccess(PrivacyTarget.ForGroup("fixture", "offline", "fixture")), "precision");
            }
            using (var host = new DesktopHost(stop, new DesktopModules(), true))
            {
                host.OpenPrivacy(directory, registry);
                host.RecoverPrivacy(); host.WaitPrivacy();
                var page = host.OpenCheckPage();
                page.Plugin.Text = "fixture"; page.Query.PerformClick(); host.WaitPrivacy();
                AssertPrivacy(!host.scope.CanAccess("fixture") && page.Details.Text.Contains("未接入") &&
                    page.Details.Text.Contains("本机未完成"), "reopen");
                AssertPrivacy(!host.modules.DrainPrivacy(target), "no-drain");
            }
            Audit.Write("privacy_check_passed source=synthetic");
        }
    }
}
#endif
