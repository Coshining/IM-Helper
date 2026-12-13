using System;
using System.IO;

namespace IMHelper.WeixinDevice.SingleTest
{
    internal sealed class SingleTestFileLedger
    {
#if SINGLE_OFFLINE
        private readonly Guid sandbox;

        internal SingleTestFileLedger(Guid sandbox)
        {
            if (sandbox == Guid.Empty) throw new ArgumentException("缺少临时测试编号");
            this.sandbox = sandbox;
        }

        internal string DirectoryPath
        {
            get { return Path.Combine(Path.GetTempPath(), "IM-Helper-SingleTest-" + sandbox.ToString("N")); }
        }
#else
        private string DirectoryPath
        {
            get
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (String.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
                    throw new InvalidOperationException("缺少用户级应用数据目录");
                return Path.Combine(root, "IMHelper", "SingleTestLicense");
            }
        }
#endif

        internal bool TryConsume()
        {
            try
            {
                string directory = DirectoryPath;
                if (!Path.IsPathRooted(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal))
                    return false;
                var folder = Directory.CreateDirectory(directory);
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                string path = Path.Combine(directory, "consumed.marker");
                using (var marker = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 1, FileOptions.WriteThrough))
                {
                    marker.WriteByte(0);
                    marker.Flush(true);
                }
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
