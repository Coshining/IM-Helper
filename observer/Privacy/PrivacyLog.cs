using System;
using System.IO;

namespace IMHelper.Privacy
{
    internal static class PrivacyLog
    {
        private const string FileName = "privacy.log";

        internal static void Write(string folder, string status)
        {
            if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(status)) return;
            try
            {
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, FileName);
                if (File.Exists(file) && new FileInfo(file).Length > 1048576)
                {
                    File.Copy(file, file + ".1", true);
                    File.Delete(file);
                }
                File.AppendAllText(file, DateTimeOffset.Now.ToString("o") + " privacy-v1 " +
                    status.Replace('\r', ' ').Replace('\n', ' ') + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
