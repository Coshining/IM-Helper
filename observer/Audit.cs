using System;
using System.IO;

internal static class Audit
{
    internal static readonly string Root = Environment.CurrentDirectory;
    private static readonly string FileName = Path.Combine(Root, "logs", "observer.log");
    private static DateTime retentionUtc = DateTime.MinValue;

    static Audit()
    {
        try { IMHelper.Diagnostics.LogRetention.Prune(Root); }
        catch (Exception) { }
        retentionUtc = DateTime.UtcNow;
    }

    internal static void Write(string status)
    {
        lock (typeof(Audit))
        {
            DateTime nowUtc = DateTime.UtcNow;
            if (nowUtc - retentionUtc >= TimeSpan.FromHours(6))
            {
                try { IMHelper.Diagnostics.LogRetention.Prune(Root); }
                catch (Exception) { }
                retentionUtc = nowUtc;
            }
            if (File.Exists(FileName) && new FileInfo(FileName).Length > 1048576)
            {
                File.Copy(FileName, FileName + ".1", true);
                File.Delete(FileName);
            }
            File.AppendAllText(FileName, DateTimeOffset.Now.ToString("o") + " " + status + Environment.NewLine);
        }
    }
}
