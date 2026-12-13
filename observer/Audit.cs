using System;
using System.IO;

internal static class Audit
{
    internal static readonly string Root = Environment.CurrentDirectory;
    private static readonly string FileName = Path.Combine(Root, "logs", "observer.log");

    internal static void Write(string status)
    {
        lock (typeof(Audit))
        {
            if (File.Exists(FileName) && new FileInfo(FileName).Length > 1048576)
            {
                File.Copy(FileName, FileName + ".1", true);
                File.Delete(FileName);
            }
            File.AppendAllText(FileName, DateTimeOffset.Now.ToString("o") + " " + status + Environment.NewLine);
        }
    }
}
