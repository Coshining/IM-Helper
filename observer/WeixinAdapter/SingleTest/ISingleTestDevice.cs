using System;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal interface ISingleTestDevice
    {
        bool ForegroundMatches(IntPtr selected);
        WindowBinding CurrentBinding(IntPtr selected);
        IdentityProof Identify(WindowBinding selected);
        EditorProof ReadVisible(Func<bool> allowed);
        bool FillFixed(EditorProof before, Func<bool> authorizeOnce);
        bool InvokeFixed(EditorProof readback, Func<bool> authorizeOnce);
        EchoProof ObserveVisible(EditorProof before, Func<bool> allowed);
    }
}
