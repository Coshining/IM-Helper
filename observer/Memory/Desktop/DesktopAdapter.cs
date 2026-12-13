#if IMHELPER_APP
using System;
using System.IO;
using IMHelper.Memory;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        internal Func<DesktopTurn, VerifiedChatTitle> MemoryTitleProvider { get; set; }
        internal event Action<DesktopTurn, MergeResult> MemoryMerged;
        internal event Action<DesktopScope, TitleRefusal> MemoryTitleRejected;
        private MemoryBridge RegisteredMemory { get; set; }

        partial void RegisterMemory()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(local)) return;
            WireMemory(new MemoryBridge(Path.Combine(local, "IM-Helper", "Memory")));
        }

        private void WireMemory(MemoryBridge bridge)
        {
            RegisteredMemory = bridge;
            bridge.Invalidated += InvalidateContext;
            bridge.ResolveTitle = turn => MemoryTitleProvider == null ? null : MemoryTitleProvider(turn);
            bridge.Merged += (turn, result) =>
            {
                var notify = MemoryMerged;
                if (notify != null) notify(turn, result);
            };
            bridge.TitleRejected += (scope, reason) =>
            {
                var notify = MemoryTitleRejected;
                if (notify != null) notify(scope, reason);
                Audit.Write("memory_title_rejected reason=" + reason);
            };
            Pages.Add("记忆与画像", scope => new MemoryPanel(scope, bridge, this));
            Observed += bridge.Observe;
            ContextSources.Add(bridge.Supply);
        }
    }
}
#endif
