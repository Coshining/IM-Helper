using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace IMHelper.App
{
    internal sealed partial class DesktopHost
    {
        private sealed class AdditionalRange
        {
            internal readonly CancellationTokenSource Stop;
            internal readonly DesktopScope Scope;
            internal readonly TabPage Page;
            internal readonly Button Disable = Ui.Button("停用此范围");
            internal IDesktopWindowSource Source;
            internal WindowWorkspaces Workspaces;

            internal AdditionalRange(CancellationToken parent, string account, string contact, bool group)
            {
                Stop = CancellationTokenSource.CreateLinkedTokenSource(parent);
                Scope = new DesktopScope(account, contact, group, false, Stop.Token);
                Page = new TabPage((account + (group ? " · 群 " : " · ") + contact).Replace("&", "&&"));
            }
        }

        private readonly List<AdditionalRange> ranges = new List<AdditionalRange>();
        private int WindowCount { get { return workspaces.Count + ranges.Sum(range => range.Workspaces.Count); } }

        private static bool SameScope(DesktopScope value, DesktopScope affected)
        {
            return value != null && value.Account == affected.Account && value.Contact == affected.Contact &&
                value.Group == affected.Group && value.Synthetic == affected.Synthetic &&
                (value == affected || (value.VerifiedPlugin != null && value.VerifiedPlugin == affected.VerifiedPlugin));
        }

        private void AddRangePage(IParallelWindowSource provider)
        {
            var tab = new TabPage("添加观察范围") { BackColor = System.Drawing.Color.White };
            var form = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true,
                FlowDirection = FlowDirection.TopDown, Padding = new Padding(18), WrapContents = false };
            var account = new TextBox { Width = 180, MaxLength = 64, AccessibleName = "附加账号" };
            var contact = new TextBox { Width = 180, MaxLength = 64, AccessibleName = "附加会话" };
            var group = new CheckBox { Text = "群聊", AutoSize = true };
            var consent = new CheckBox { Text = "允许当前插件在本机观察这个附加范围", AutoSize = true };
            var add = Ui.Button("启用附加范围", true);
            var result = Ui.Label("每个范围单独授权；新增范围不授权出机、托管、切窗或发送。", 600);
            foreach (var field in new[] { account, contact }) field.TextChanged += delegate { consent.Checked = false; };
            group.CheckedChanged += delegate { consent.Checked = false; };
            add.Click += delegate {
                string owner = account.Text.Trim(), peer = contact.Text.Trim();
                bool approved = consent.Checked; consent.Checked = false;
                if (!approved || owner.Length == 0 || peer.Length == 0 || peer == "文件传输助手" || processingPrivacy ||
                    locked || exiting || provider != observer || scope == null || scope.Stop.IsCancellationRequested ||
                    new[] { scope }.Concat(ranges.Select(range => range.Scope)).Any(value =>
                        value.Account == owner && value.Contact == peer && value.Group == group.Checked))
                { result.Text = "无法启用：请核对范围、重复项和本次授权。"; return; }
                Guard(() => OpenRange(provider, owner, peer, group.Checked));
            };
            form.Controls.AddRange(new Control[] { Ui.Label("插件：" + Console.Mode.Text, 600),
                Ui.Row(Ui.Label("账号", 60), account, Ui.Label("会话", 60), contact, group), consent, add, result });
            tab.Controls.Add(form); Console.Tabs.TabPages.Add(tab);
        }

        private void OpenRange(IParallelWindowSource provider, string account, string contact, bool group)
        {
            var range = new AdditionalRange(scope.Stop, account, contact, group);
            try
            {
                if (privacy != null) { Protect(range.Scope); range.Scope.RequestPrivacyCleanup = null; }
                var instance = provider.OpenRange(range.Scope);
                if (instance == null || instance == observer || ranges.Any(value => value.Source == instance))
                    throw new InvalidOperationException();
                range.Source = instance;
                if (locked || exiting || range.Scope.Stop.IsCancellationRequested || observer != provider)
                    throw new OperationCanceledException();
                var surface = new Panel { Dock = DockStyle.Fill };
                var header = Ui.Row(range.Disable, Ui.Label("附加范围 · 工具页仅对应主范围", 450));
                header.Dock = DockStyle.Top;
                range.Page.Controls.Add(surface); range.Page.Controls.Add(header);
                range.Workspaces = new WindowWorkspaces(Console, modules, range.Source, range.Scope, testing,
                    () => !locked && !exiting && !stop.WaitOne(0) && ranges.Contains(range), Pause, surface);
                range.Disable.Click += delegate { Guard(() => CloseRange(range)); };
                ranges.Add(range);
                Console.Tabs.TabPages.Add(range.Page); Console.Tabs.SelectedTab = range.Page;
                UpdateRanges();
            }
            catch { CloseRange(range); throw; }
        }

        private void UpdateRanges()
        {
            workspaces.Update();
            var seen = new HashSet<IntPtr>(workspaces.Handles);
            foreach (var range in ranges.ToArray())
            {
                range.Workspaces.Update();
                foreach (var handle in range.Workspaces.Handles)
                    if (!seen.Add(handle)) throw new InvalidOperationException();
            }
        }

        private void CloseRange(AdditionalRange range)
        {
            ranges.Remove(range);
            StopPart(range.Stop.Cancel);
            if (range.Workspaces != null) StopPart(range.Workspaces.Dispose);
            if (range.Source != null) StopPart(range.Source.Dispose);
            range.Page.Dispose(); range.Stop.Dispose();
        }
    }
}
