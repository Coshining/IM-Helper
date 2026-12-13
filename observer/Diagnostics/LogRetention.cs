using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IMHelper.Diagnostics
{
    internal enum RetentionDisposition
    {
        Owned,
        Unknown,
        OutOfBounds,
        ReparsePoint,
        AgeUnverifiable,
        DeleteFailed
    }

    internal sealed class RetentionFile
    {
        internal string Name;
        internal long Bytes;
        internal DateTime LastWriteUtc;
        internal bool Expired;
        internal RetentionDisposition Disposition;
    }

    internal sealed class RetentionReport
    {
        internal readonly List<RetentionFile> Files = new List<RetentionFile>();
        internal readonly List<string> Warnings = new List<string>();
        internal int UnknownCount;
        internal int OutOfBoundsCount;
        internal int ReparsePointCount;
        internal int AgeUnverifiableCount;
        internal int DeleteFailedCount;

        internal int OwnedCount
        {
            get { return Files.Count(file => file.Disposition == RetentionDisposition.Owned); }
        }

        internal int ExpiredCount
        {
            get { return Files.Count(file => file.Disposition == RetentionDisposition.Owned && file.Expired); }
        }
    }

    internal sealed class RetentionResult
    {
        internal readonly RetentionReport Report;
        internal int DeletedCount;

        internal RetentionResult(RetentionReport report)
        {
            Report = report;
        }
    }

    internal static class LogRetention
    {
        internal static string ResolveLogsDirectory(string root)
        {
            if (String.IsNullOrWhiteSpace(root)) return null;
            try
            {
                string fullRoot = Path.GetFullPath(root);
                string logs = Path.GetFullPath(Path.Combine(fullRoot, "logs"));
                string prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.OrdinalIgnoreCase)
                    ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
                if (!logs.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
                if (!Directory.Exists(logs)) return null;
                var directory = new DirectoryInfo(logs);
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                return logs;
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static RetentionReport Inspect(string root)
        {
            var report = new RetentionReport();
            string logs = ResolveLogsDirectory(root);
            if (logs == null)
            {
                report.Warnings.Add("logs directory missing, unsafe or outside root");
                return report;
            }

            string[] paths;
            try { paths = Directory.GetFiles(logs, "*", SearchOption.TopDirectoryOnly); }
            catch (Exception error)
            {
                report.Warnings.Add(error.GetType().Name);
                return report;
            }

            DateTime nowUtc = DateTime.UtcNow;
            foreach (string path in paths)
            {
                var file = new RetentionFile { Name = Path.GetFileName(path) };
                if (!IsInside(logs, path))
                {
                    file.Disposition = RetentionDisposition.OutOfBounds;
                    report.OutOfBoundsCount++;
                    report.Files.Add(file);
                    continue;
                }

                FileInfo info;
                try
                {
                    info = new FileInfo(path);
                    file.Bytes = info.Length;
                    file.LastWriteUtc = info.LastWriteTimeUtc;
                }
                catch (Exception error)
                {
                    report.Warnings.Add(Path.GetFileName(path) + ":" + error.GetType().Name);
                    continue;
                }

                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    file.Disposition = RetentionDisposition.ReparsePoint;
                    report.ReparsePointCount++;
                    report.Files.Add(file);
                    continue;
                }
                if (!RetentionPolicy.Owns(file.Name))
                {
                    file.Disposition = RetentionDisposition.Unknown;
                    report.UnknownCount++;
                    report.Files.Add(file);
                    continue;
                }

                file.Disposition = RetentionDisposition.Owned;
                if (!RetentionPolicy.IsAgeVerifiable(file.LastWriteUtc, nowUtc))
                {
                    file.Expired = false;
                    report.AgeUnverifiableCount++;
                    report.Files.Add(file);
                    continue;
                }
                file.Expired = RetentionPolicy.IsExpired(file.LastWriteUtc, nowUtc);
                report.Files.Add(file);
            }
            return report;
        }

        internal static RetentionResult Prune(string root)
        {
            var report = Inspect(root);
            var result = new RetentionResult(report);
            string logs = ResolveLogsDirectory(root);
            if (logs == null) return result;

            foreach (var file in report.Files.Where(file =>
                file.Disposition == RetentionDisposition.Owned && file.Expired).ToArray())
            {
                string path = Path.Combine(logs, file.Name);
                if (!IsInside(logs, path))
                {
                    file.Disposition = RetentionDisposition.OutOfBounds;
                    report.OutOfBoundsCount++;
                    continue;
                }
                try
                {
                    File.Delete(path);
                    result.DeletedCount++;
                }
                catch (Exception)
                {
                    file.Disposition = RetentionDisposition.DeleteFailed;
                    report.DeleteFailedCount++;
                }
            }
            return result;
        }

        private static bool IsInside(string logsDirectory, string filePath)
        {
            string fullPath = Path.GetFullPath(filePath);
            string prefix = logsDirectory.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.OrdinalIgnoreCase)
                ? logsDirectory : logsDirectory + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && fullPath.Length > prefix.Length;
        }
    }
}
