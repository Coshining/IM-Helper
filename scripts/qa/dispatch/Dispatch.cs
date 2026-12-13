using System;
using System.Linq;

internal static partial class Desktop
{
    internal static void PollWindowEvents() { Dispatch.Poll(); }
    internal static bool IsWindowVisible(IntPtr handle) { return !Bounds(handle).IsEmpty; }
    internal static string Caption(IntPtr handle, bool className) { return className ? "QtFixture" : Caption(handle); }
}

internal static class Dispatch
{
    internal static int Count;
    internal static int RoleReads;
    internal static Action Next;
    internal static string Override = null;

    internal static void Poll()
    {
        Count++;
        var message = Next;
        Next = null;
        if (message != null) message();
    }

    internal static string Role(IntPtr handle)
    {
        RoleReads++;
        var layer = Desktop.Layers.Single(item => item.Target.Handle == handle);
        return Override ?? (layer.Target.Kind == Kind.Main ? "mmui::MainWindow" : "mmui::ChatSingleWindow");
    }
}
