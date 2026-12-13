using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using IMHelper.Diagnostics;

internal static class DiagnosticsChecks
{
    private static int failures;

    private static void Check(bool condition, string label)
    {
        Console.WriteLine((condition ? "PASS " : "FAIL ") + label);
        if (!condition) failures++;
    }

    private static string PathUnder(string root, params string[] parts)
    {
        string path = root;
        foreach (string part in parts) path = Path.Combine(path, part);
        return path;
    }

    private static void WriteText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private static void SetAge(string path, DateTime utc)
    {
        File.SetLastWriteTimeUtc(path, utc);
    }

    private static void Retention()
    {
        string root = Path.Combine(Environment.CurrentDirectory, "retention");
        string logs = PathUnder(root, "logs");
        Directory.CreateDirectory(logs);
        DateTime old = DateTime.UtcNow.AddDays(-20);
        DateTime recent = DateTime.UtcNow.AddDays(-1);

        WriteText(PathUnder(logs, "observer.log"), "old-owned");
        SetAge(PathUnder(logs, "observer.log"), old);
        WriteText(PathUnder(logs, "replies.log.1"), "old-rotation");
        SetAge(PathUnder(logs, "replies.log.1"), old.AddHours(1));
        WriteText(PathUnder(logs, "learning-20261201.log"), "old-learning");
        SetAge(PathUnder(logs, "learning-20261201.log"), old.AddHours(2));
        WriteText(PathUnder(logs, "observer-control.log"), "recent-owned");
        SetAge(PathUnder(logs, "observer-control.log"), recent);
        WriteText(PathUnder(logs, "unknown.log"), "old-unknown");
        SetAge(PathUnder(logs, "unknown.log"), old);
        WriteText(PathUnder(logs, "observer.log.bak"), "old-suffix");
        SetAge(PathUnder(logs, "observer.log.bak"), old);

        var result = LogRetention.Prune(root);
        Check(result.DeletedCount == 3, "retention.deletedThree");
        Check(!File.Exists(PathUnder(logs, "observer.log")), "retention.observerRemoved");
        Check(!File.Exists(PathUnder(logs, "replies.log.1")), "retention.rotationRemoved");
        Check(!File.Exists(PathUnder(logs, "learning-20261201.log")), "retention.learningRemoved");
        Check(File.Exists(PathUnder(logs, "observer-control.log")), "retention.recentKept");
        Check(File.Exists(PathUnder(logs, "unknown.log")), "retention.unknownKept");
        Check(File.Exists(PathUnder(logs, "observer.log.bak")), "retention.unknownSuffixKept");

        string futureRoot = Path.Combine(Environment.CurrentDirectory, "future");
        string futureLog = PathUnder(futureRoot, "logs", "observer.log");
        WriteText(futureLog, "future-owned");
        SetAge(futureLog, DateTime.UtcNow.AddDays(1));
        LogRetention.Prune(futureRoot);
        Check(File.Exists(futureLog), "retention.futureKept");

        string unverifiableRoot = Path.Combine(Environment.CurrentDirectory, "unverifiable");
        string unverifiableLog = PathUnder(unverifiableRoot, "logs", "observer.log");
        WriteText(unverifiableLog, "bad-age");
        SetAge(unverifiableLog, new DateTime(1999, 12, 31, 23, 59, 59, DateTimeKind.Utc));
        var unverifiable = LogRetention.Prune(unverifiableRoot);
        Check(File.Exists(unverifiableLog), "retention.ageUnverifiableKept");
        Check(unverifiable.Report.AgeUnverifiableCount == 1, "retention.ageCounted");

        string nestedRoot = Path.Combine(Environment.CurrentDirectory, "nested");
        string nestedLog = PathUnder(nestedRoot, "logs", "sub", "observer.log");
        WriteText(nestedLog, "nested");
        SetAge(nestedLog, old);
        LogRetention.Prune(nestedRoot);
        Check(File.Exists(nestedLog), "retention.nestedNotScanned");
    }

    private static string ReadEntry(string zipPath, string entryName)
    {
        using (var stream = File.OpenRead(zipPath))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            var entry = archive.GetEntry(entryName);
            if (entry == null) return null;
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                return reader.ReadToEnd();
        }
    }

    private static void PreviewAndExport()
    {
        string root = Path.Combine(Environment.CurrentDirectory, "preview");
        string logs = PathUnder(root, "logs");
        Directory.CreateDirectory(logs);
        string secret = "SECRET-synthetic-marker";
        WriteText(PathUnder(logs, "observer.log"), secret);
        SetAge(PathUnder(logs, "observer.log"), DateTime.UtcNow.AddDays(-3));
        WriteText(PathUnder(logs, "replies.log"), secret);
        SetAge(PathUnder(logs, "replies.log"), DateTime.UtcNow.AddDays(-2));
        WriteText(PathUnder(logs, "unknown.log"), secret);
        SetAge(PathUnder(logs, "unknown.log"), DateTime.UtcNow.AddDays(-30));

        var preview = DiagnosticService.BuildPreview(root);
        string text = preview.ToText();
        Check(text.Contains(DiagnosticPreview.Version), "preview.version");
        Check(text.Contains("保留策略: 14 天"), "preview.retentionDays");
        Check(text.Contains("observer.log") && text.Contains("replies.log"), "preview.ownedFiles");
        Check(!text.Contains(secret), "preview.noLogBody");
        Check(!text.Contains(root), "preview.noAbsoluteRoot");
        Check(preview.Files.Length == 2, "preview.ownedCount");
        Check(DiagnosticPreview.Whitelist.Length >= 6, "preview.whitelist");
        Check(preview.Retention.UnknownCount == 1, "preview.unknownCount");

        var exported = DiagnosticService.ExportConfirmed(root, preview);
        string zipPath = PathUnder(root, "logs", Path.GetFileName(exported.RelativePath));
        Check(File.Exists(zipPath), "export.fileCreated");
        Check(exported.Bytes > 0, "export.bytes");
        string exportedText = ReadEntry(zipPath, "diagnostic-preview.txt");
        Check(exportedText != null && exportedText.Contains(DiagnosticPreview.Version), "export.previewEntry");
        Check(exportedText != null && !exportedText.Contains(secret), "export.noLogBody");
        string manifest = ReadEntry(zipPath, "manifest.txt");
        Check(manifest != null && manifest.Contains("manifest=" + DiagnosticPreview.Version), "export.manifest");
    }

    private static void AuditIntegration()
    {
        string root = Path.Combine(Environment.CurrentDirectory, "audit");
        string logs = PathUnder(root, "logs");
        Directory.CreateDirectory(logs);
        string log = PathUnder(logs, "observer.log");
        string secret = "AUDIT_SECRET_OLD";
        WriteText(log, secret);
        SetAge(log, DateTime.UtcNow.AddDays(-20));
        Environment.CurrentDirectory = root;

        Audit.Write("synthetic-audit-check");
        string after = File.ReadAllText(log);
        Check(!after.Contains(secret), "audit.oldLogPruned");
        Check(after.Contains("synthetic-audit-check"), "audit.newLineWritten");
    }

    private static int Main(string[] args)
    {
        if (args.Length != 1) return 1;
        string root = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(root);
        Environment.CurrentDirectory = root;
        Retention();
        PreviewAndExport();
        AuditIntegration();
        Console.WriteLine("INFO completed failures=" + failures);
        return failures == 0 ? 0 : 1;
    }
}
