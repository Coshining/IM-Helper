using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal interface ISingleTestClock
    {
        DateTime UtcNow { get; }
    }

    internal sealed class SingleTestClock : ISingleTestClock
    {
        internal SingleTestClock()
        {
        }

        public DateTime UtcNow
        {
            get { return DateTime.UtcNow; }
        }
    }

    internal static class SingleTestFingerprint
    {
        private static string Hex(byte[] bytes)
        {
            var text = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes) text.Append(value.ToString("X2", CultureInfo.InvariantCulture));
            return text.ToString();
        }

        internal static string Text(string value)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(new UTF8Encoding(false, true).GetBytes(value ?? String.Empty));
                return Hex(bytes);
            }
        }
    }
}
