using System;
using System.IO;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal interface ISingleTestConsumptionStore
    {
        bool IsConsumed();
        bool TryConsume();
    }

    internal sealed class SingleTestFileLedger : ISingleTestConsumptionStore
    {
        private readonly string directory;
        private readonly string path;

        internal SingleTestFileLedger(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) throw new ArgumentException("无效单次测试账本目录");
            this.directory = Path.GetFullPath(directory);
            path = Path.Combine(this.directory, "consumed.marker");
        }

        internal static string DefaultDirectory()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrWhiteSpace(local)) throw new InvalidOperationException("缺少用户级应用数据目录");
            return Path.Combine(local, "IMHelper", "SingleTestLicense");
        }

        public bool IsConsumed()
        {
            EnsureDirectory();
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    return true;
                }
            }
            catch (FileNotFoundException)
            {
                return false;
            }
        }

        public bool TryConsume()
        {
            EnsureDirectory();
            if (IsConsumed()) return false;
            try
            {
                using (var marker = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    marker.WriteByte(0);
                    marker.Flush(true);
                    return true;
                }
            }
            catch (IOException)
            {
                if (IsConsumed()) return false;
                throw;
            }
        }

        private void EnsureDirectory()
        {
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
        }
    }
}
