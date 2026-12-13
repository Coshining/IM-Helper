using System;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal sealed class SyntheticSingleTestDevice : ISingleTestDevice
    {
        private readonly SingleTestSubject subject;
        private readonly SingleTestWindow window;

        internal int Reads;
        internal int Fills;
        internal int Invokes;
        internal int Observes;
        internal bool ReadThrows;
        internal bool FillThrows;
        internal bool InvokeThrows;
        internal bool ObserveThrows;
        internal bool FillResult = true;
        internal bool InvokeResult = true;
        internal bool EmptyInput = true;
        internal bool NoComposition = true;
        internal bool NoIntervention = true;
        internal long TailPosition = 10;
        internal string InputDigest = SingleTestFingerprint.Text(String.Empty);
        internal string ReadbackDigest;
        internal int ObserveNullsBeforeEcho;
        internal SingleTestEcho Echo;

        internal SyntheticSingleTestDevice(SingleTestSubject subject, SingleTestWindow window)
        {
            if (subject == null || !subject.Valid || window == null || !window.Valid)
                throw new ArgumentException("无效合成单次测试设备");
            this.subject = subject;
            this.window = window;
        }

        public SingleTestSnapshot Read(Func<bool> allowed)
        {
            Reads++;
            if (ReadThrows) throw new InvalidOperationException("synthetic read");
            if (allowed == null || !allowed()) return null;
            return new SingleTestSnapshot(subject, window, TailPosition, EmptyInput,
                NoComposition, NoIntervention, InputDigest, null);
        }

        public bool Fill(SingleTestSnapshot frame, SingleTestText text, Func<bool> allowed)
        {
            Fills++;
            if (FillThrows) throw new InvalidOperationException("synthetic fill");
            if (frame == null || text == null || allowed == null || !allowed() ||
                !text.Matches(SingleTestText.Fixed)) return false;
            if (!frame.EmptyInput || !frame.NoComposition || !frame.NoIntervention ||
                frame.InputDigest != SingleTestFingerprint.Text(String.Empty)) return false;
            if (!FillResult) return false;
            EmptyInput = false;
            InputDigest = ReadbackDigest ?? text.Digest;
            return true;
        }

        public bool Invoke(SingleTestSnapshot frame, SingleTestText text, Func<bool> allowed)
        {
            Invokes++;
            if (InvokeThrows) throw new InvalidOperationException("synthetic invoke");
            if (frame == null || text == null || allowed == null || !allowed() ||
                !text.Matches(SingleTestText.Fixed)) return false;
            if (EmptyInput || InputDigest != text.Digest) return false;
            return InvokeResult;
        }

        public SingleTestEcho Observe(SingleTestSnapshot frame)
        {
            Observes++;
            if (ObserveThrows) throw new InvalidOperationException("synthetic observe");
            if (ObserveNullsBeforeEcho > 0)
            {
                ObserveNullsBeforeEcho--;
                return null;
            }
            return Echo;
        }
    }
}
