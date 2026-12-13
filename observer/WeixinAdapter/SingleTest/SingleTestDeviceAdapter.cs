using System;
using IMHelper.Decisions;
using IMHelper.WeixinDevice;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal sealed class SingleTestDeviceAdapter : ISingleTestDevice
    {
        private readonly IChatDevice device;
        private readonly SingleTestSubject subject;
        private readonly SingleTestWindow window;
        private readonly Func<bool> noComposition;
        private readonly Func<bool> noIntervention;

        internal SingleTestDeviceAdapter(IChatDevice device, SingleTestSubject subject,
            SingleTestWindow window, Func<bool> noComposition, Func<bool> noIntervention)
        {
            if (device == null || subject == null || !subject.Valid || window == null || !window.Valid ||
                noComposition == null || noIntervention == null)
                throw new ArgumentException("无效单次测试设备适配器");
            this.device = device;
            this.subject = subject;
            this.window = window;
            this.noComposition = noComposition;
            this.noIntervention = noIntervention;
        }

        public SingleTestSnapshot Read(Func<bool> allowed)
        {
            if (allowed == null || !allowed()) return null;
            Reading reading = device.Read();
            if (reading == null) return null;
            string input = device.Input(reading);
            if (input == null) return null;
            return new SingleTestSnapshot(subject, window, reading.Tail, input.Length == 0,
                noComposition(), noIntervention(), SingleTestFingerprint.Text(input), reading);
        }

        public bool Fill(SingleTestSnapshot frame, SingleTestText text, Func<bool> allowed)
        {
            if (frame == null || frame.Reading == null || text == null || allowed == null) return false;
            return device.Fill(frame.Reading, text.Value, allowed);
        }

        public bool Invoke(SingleTestSnapshot frame, SingleTestText text, Func<bool> allowed)
        {
            if (frame == null || frame.Reading == null || text == null || allowed == null) return false;
            return device.Invoke(frame.Reading, text.Value, allowed);
        }

        public SingleTestEcho Observe(SingleTestSnapshot frame)
        {
            if (frame == null || frame.Reading == null) return null;
            Echo echo = device.Observe(frame.Reading);
            if (echo == null) return null;
            SingleTestEchoKind kind = echo.Kind == EchoKind.NewSelfBubble
                ? SingleTestEchoKind.NewSelfBubble
                : echo.Kind == EchoKind.FailureMarker
                    ? SingleTestEchoKind.FailureMarker
                    : SingleTestEchoKind.Unknown;
            return new SingleTestEcho(subject, window, kind, echo.Position, echo.FromSelf, true,
                SingleTestFingerprint.Text(echo.Body));
        }
    }
}
