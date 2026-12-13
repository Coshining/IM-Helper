#if IMHELPER_APP
using System;
using System.IO;
using IMHelper.Memory;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        partial void RegisterMemory()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(local)) return;
            WireMemory(new MemoryBridge(Path.Combine(local, "IM-Helper", "Memory")));
        }

        private void WireMemory(MemoryBridge bridge)
        {
            bridge.Invalidated += InvalidateContext;
            Pages.Add("记忆与画像", scope => new MemoryPanel(scope, bridge));
            Observed += bridge.Observe;
            ContextSources.Add(bridge.Supply);
        }
    }
}
#endif
