using System;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal interface ISingleTestDevice
    {
        SingleTestSnapshot Read(Func<bool> allowed);
        bool Fill(SingleTestSnapshot frame, SingleTestText text, Func<bool> allowed);
        bool Invoke(SingleTestSnapshot frame, SingleTestText text, Func<bool> allowed);
        SingleTestEcho Observe(SingleTestSnapshot frame);
    }
}
