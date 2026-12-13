using System;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed class PrivacyPage : UserControl
    {
        internal readonly ComboBox Kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 165 };
        internal readonly TextBox Plugin = new TextBox { Width = 160, MaxLength = 256, AccessibleName = "查票插件编号" };
        internal readonly Button Request = Ui.Button("清理已核验范围…");
        internal readonly Button Query = Ui.Button("查询票据", true);
        internal readonly Button RefreshLocal = Ui.Button("回读本机云端凭证");
        internal readonly TextBox Details = ReportBox("");

        internal PrivacyPage(DesktopScope value)
        {
            Kind.Items.AddRange(new[] { value.Group ? "当前群聊" : "当前私聊", "账号专属缓存", "插件授权缓存" });
            Kind.SelectedIndex = 0;
            Plugin.Text = value.VerifiedPlugin ?? "";
            var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
                FlowDirection = FlowDirection.TopDown, Padding = new Padding(12), WrapContents = false };
            header.Controls.AddRange(new Control[] {
                Ui.Label("账号：" + value.Account + (value.Group ? "　群：" : "　联系人：") + value.Contact, 625),
                Ui.Label("删除只认当前核验凭证。离线请从记忆档案申请；此处填写编号只能查票，不能指定删除对象。", 625),
                Ui.Row(Kind, Request), Ui.Row(Ui.Label("查票插件编号", 112), Plugin, Query, RefreshLocal),
                Ui.Label("本机清理目标为确认后 24 小时内。未运行、缺少接入或核验失败可能延迟。此页不联网。", 625) });
            Controls.Add(Details); Controls.Add(header);
            Plugin.TextChanged += delegate { Details.Clear(); };
            Kind.SelectedIndexChanged += delegate { Details.Clear(); };
        }

        internal static TextBox ReportBox(string text)
        {
            return new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
                ReadOnly = true, Text = text, BackColor = Color.White, AccessibleName = "清理进度" };
        }

        internal static PrivacyTarget Target(PrivacyTarget exact, int kind)
        {
            if (kind == 0) return exact;
            if (kind == 1) return PrivacyTarget.ForAccount(exact.PluginId, exact.Account);
            if (kind == 2) return PrivacyTarget.ForPlugin(exact.PluginId);
            throw new ArgumentOutOfRangeException("kind");
        }

        private static string Describe(PrivacyTarget target)
        {
            string text = "插件：" + target.PluginId;
            if (target.Kind == PrivacyTargetKind.Plugin) return text + "\r\n全部账号撤权，仅清插件授权缓存，不卸载插件。";
            text += "\r\n账号：" + target.Account;
            if (target.Kind == PrivacyTargetKind.Account) return text + "\r\n该账号全部会话撤权，仅清账号专属派生物，不逐条删除会话。";
            return text + (target.Group ? "\r\n群聊：" : "\r\n私聊：") + target.Contact + "\r\n仅处理该会话专属档案、画像、索引、草稿及适用的学习派生物。";
        }

        private static string ModuleName(PrivacyModule module)
        {
            switch (module)
            {
                case PrivacyModule.Memory: return "记忆";
                case PrivacyModule.Decisions: return "决策";
                case PrivacyModule.Context: return "知识与策略";
                case PrivacyModule.Learning: return "训练";
                case PrivacyModule.Replies: return "回复";
                case PrivacyModule.Moments: return "动态";
                case PrivacyModule.Plugins: return "插件";
                case PrivacyModule.Weixin: return "微信";
                default: return "未知模块";
            }
        }

        internal static string Prompt(PrivacyTarget target, ModuleProgress[] integration)
        {
            var unavailable = integration.Where(item => item.Failure != CleanupFailure.None).Select(item => ModuleName(item.Module));
            return Describe(target) + "\r\n\r\n确认后立即撤权，本机删除不可逆。不修改原 IM 记录，独立备注和导出副本另管。" +
                "\r\n云端资源须另行授权处理；不保证模型逐条遗忘。未核实排空前不删除。" +
                "\r\n未接入或不可用：" + (unavailable.Any() ? String.Join("、", unavailable) : "未发现（仍需核验）") +
                "\r\n\r\n仍要确认撤权并清理吗？";
        }

        internal static string Report(CleanupTicket ticket)
        {
            var text = new StringBuilder(Describe(ticket.Target));
            text.AppendLine().AppendLine("票据：" + ticket.Id.ToString("N"));
            text.AppendLine("确认：" + ticket.ConfirmedUtc.ToLocalTime() + "　期限：" + ticket.DeadlineUtc.ToLocalTime());
            text.AppendLine(ticket.Revocation == CleanupState.Verified ? "撤销已核验" : "已阻断访问，撤销未核实，暂不删除");
            text.AppendLine((ticket.LocalCompletedUtc.HasValue ? "本机已核销" : "本机未完成") + (ticket.DeadlineMissed ? "（曾超期）" : ""));
            foreach (var item in ticket.Items)
            {
                text.AppendLine(ModuleName(item.Module) + "：" + item.Status + "，尝试 " + item.Attempts + " 次" +
                    (item.Failure == CleanupFailure.None ? "" : "（" + item.Failure + "）"));
                if (item.CloudFailure != CleanupFailure.None) text.AppendLine("云端凭证不足：" + item.CloudFailure);
                foreach (var record in item.Cloud)
                {
                    string state = record.State == CloudCleanupState.Confirmed ? "已核验回执" :
                        record.State == CloudCleanupState.ManualRequired ? "需人工处理" :
                        record.State == CloudCleanupState.Requested ? "已申请，待回执" : "待处理";
                    text.AppendLine("版本 " + record.Version.ToString("N") + " / " + record.Kind + " " + record.Resource.ToString("N") + "：" + state);
                }
            }
            return text.AppendLine(ticket.CloudPending ? "有云端待办，请另行处理。" : "仅显示本机可核对凭证；无记录不代表云端已清理。").ToString();
        }
    }
}
