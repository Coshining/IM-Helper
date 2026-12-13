using System;
using System.Globalization;

namespace IMHelper.App
{
    internal static class AssistantTarget
    {
        internal static IntPtr Parse(string text)
        {
            text = (text ?? "").Trim();
            bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            uint value;
            if (!UInt32.TryParse(hex ? text.Substring(2) : text, hex ? NumberStyles.HexNumber : NumberStyles.None,
                CultureInfo.InvariantCulture, out value) || value == 0 || value == UInt32.MaxValue) return IntPtr.Zero;
            return new IntPtr((long)value);
        }

        internal static bool Valid(DesktopScope scope, ObservedChat frame)
        {
            return Valid(scope, frame, Desktop.GetForegroundWindow);
        }

        internal static bool Valid(DesktopScope scope, ObservedChat frame, Func<IntPtr> foreground)
        {
            if (scope == null || scope.Group || scope.Synthetic || scope.Stop.IsCancellationRequested ||
                scope.Contact != "文件传输助手" || frame == null || frame.Identity == null ||
                frame.Identity.Plugin != "weixin" || frame.Window == IntPtr.Zero || frame.Window != scope.AuthorizedWindow || frame.View == null ||
                frame.View.Title != scope.Contact || foreground() != frame.Window) return false;
            return frame.Identity.Valid(scope) && foreground() == frame.Window;
        }
    }
}
