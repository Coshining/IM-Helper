#if IMHELPER_APP
using System;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using IMHelper.App;
using IMHelper.Decisions;

namespace IMHelper.WeixinDevice
{
    internal sealed class Profile
    {
        internal Func<WindowProof, bool> AssistantRole { get; set; }
        internal Func<WindowProof, string> Account { get; set; }
        internal Func<WindowProof, string> Contact { get; set; }
        internal Func<AutomationElement, AutomationElement, Reading> Round { get; set; }
        internal Func<AutomationElement, Message> Direction { get; set; }
        internal Func<AutomationElement, EchoKind> Delivery { get; set; }
        internal Func<bool> NoIntervention { get; set; }
        internal Func<DesktopScope, bool> DailyConsent { get; set; }
        internal Func<DesktopScope, Target> DailyTarget { get; set; }
        internal Func<Target, DesktopScope, bool> DailyIdentity { get; set; }
        internal Func<AutomationElement, string> ListAccount { get; set; }
        internal Func<AutomationElement, Unread> Unread { get; set; }
        internal Func<AutomationElement, Unread, bool> Selected { get; set; }
    }

    internal sealed class WindowGrant
    {
        private readonly DesktopScope scope;
        private readonly WindowProof original;
        private bool retired;

        internal WindowGrant(DesktopScope scope) { this.scope = scope; original = scope.SelectedWindow; }

        internal static bool Restricted(DesktopScope scope)
        {
            return scope.SelectedWindow != null || scope.AuthorizedWindow != IntPtr.Zero || scope.Contact == "文件传输助手";
        }

        private bool Live()
        {
            return !retired && !scope.Synthetic && !scope.Group && scope.Contact == "文件传输助手" &&
                !String.IsNullOrWhiteSpace(scope.Account) && scope.Stop.CanBeCanceled && !scope.Stop.IsCancellationRequested &&
                original != null && original == scope.SelectedWindow && original.Handle != IntPtr.Zero &&
                original.Handle == scope.AuthorizedWindow && original.Pid > 0 && original.ThreadId > 0 &&
                original.ProcessStart > 0 && original.Generation > 0 && original.Lost.CanBeCanceled &&
                !original.Lost.IsCancellationRequested && original.Valid != null;
        }

        private bool Current(Func<bool> valid)
        {
            return Live() && valid != null && valid() && original.Valid() && Live();
        }

        internal bool CurrentFor(DesktopScope owner)
        {
            if (owner == scope && Current(() => true)) return true;
            retired = true;
            return false;
        }

        internal bool Verify(Profile profile, Func<bool> valid)
        {
            try
            {
                if (Current(valid) && profile.AssistantRole != null && profile.Account != null && profile.Contact != null &&
                    profile.AssistantRole(original) && Current(valid) && profile.Account(original) == scope.Account &&
                    Current(valid) && profile.Contact(original) == scope.Contact && Current(valid)) return true;
            }
            catch (Exception) { }
            retired = true;
            return false;
        }
    }

    internal sealed class Preflight
    {
        private readonly Profile profile;
        private readonly ConditionalWeakTable<DesktopScope, WindowGrant> grants = new ConditionalWeakTable<DesktopScope, WindowGrant>();
        internal Preflight(Profile profile) { this.profile = profile; }

        internal WindowGrant Grant(DesktopScope scope)
        {
            return grants.GetValue(scope, selected => new WindowGrant(selected));
        }

        private bool Verify(DesktopScope scope, Func<bool> valid)
        {
            return scope != null && WindowGrant.Restricted(scope) &&
                Grant(scope).Verify(profile, valid);
        }

        internal string Check(DesktopScope scope, Func<bool> valid)
        {
            return Verify(scope, valid) ? "仅核实原窗口身份。未授权读取消息、输入、发送或托管。" :
                "拒绝：缺少原窗口生命周期、持续前台或账号及联系人强身份凭据。未读取聊天、草稿或控件后代。";
        }

        internal IChatDevice Connect(DesktopScope scope)
        {
            if (scope == null || scope.Synthetic || scope.Stop.IsCancellationRequested) return null;
            if (WindowGrant.Restricted(scope)) return null;
            if (profile.DailyConsent == null || profile.DailyTarget == null || profile.DailyIdentity == null ||
                profile.Round == null || !scope.Stop.CanBeCanceled || !profile.DailyConsent(scope)) return null;
            var target = profile.DailyTarget(scope);
            if (target == null || target.Kind == Kind.Unknown || target.ProcessStart <= 0 || target.ThreadId <= 0) return null;
            return new UiaChat(target, () => !scope.Stop.IsCancellationRequested && profile.DailyConsent(scope) &&
                profile.DailyIdentity(target, scope), profile.NoIntervention, profile.Round, profile.Direction, profile.Delivery);
        }
    }
}
#endif
