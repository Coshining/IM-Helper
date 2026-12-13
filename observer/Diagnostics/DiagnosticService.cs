using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace IMHelper.Diagnostics
{
    internal sealed class DiagnosticFile
    {
        internal string Name;
        internal long Bytes;
        internal DateTime LastWriteUtc;
        internal bool Expired;
    }

    internal sealed class DiagnosticPreview
    {
        internal const string Version = "diagnostics-v1";
        internal static readonly string[] Whitelist = new[]
        {
            "generated_utc",
            "retention_days",
            "log_name",
            "log_bytes",
            "log_last_write_utc",
            "retention_state"
        };
        internal DateTimeOffset GeneratedUtc;
        internal int RetentionDays;
        internal string LogsDirectory = "logs";
        internal DiagnosticFile[] Files;
        internal RetentionReport Retention;

        internal string ToText()
        {
            var builder = new StringBuilder();
            builder.AppendLine("IM-Helper 诊断预览 " + Version);
            builder.AppendLine("生成时间(UTC): " + GeneratedUtc.ToString("o"));
            builder.AppendLine("保留策略: " + RetentionDays + " 天");
            builder.AppendLine("日志目录: " + LogsDirectory);
            builder.AppendLine("允许字段: " + String.Join(", ", Whitelist));
            builder.AppendLine("日志文件:");
            if (Files == null || Files.Length == 0)
            {
                builder.AppendLine(" - 无");
            }
            else
            {
                foreach (var file in Files)
                    builder.AppendLine(" - " + file.Name + " | bytes=" + file.Bytes +
                        " | lastWriteUtc=" + file.LastWriteUtc.ToString("o") + " | expired=" + file.Expired);
            }
            builder.AppendLine("保留扫描: owned=" + Retention.OwnedCount + " expired=" + Retention.ExpiredCount +
                " unknown=" + Retention.UnknownCount + " outOfBounds=" + Retention.OutOfBoundsCount +
                " reparsePoint=" + Retention.ReparsePointCount + " ageUnverifiable=" + Retention.AgeUnverifiableCount);
            builder.AppendLine("说明: 仅导出白名单字段，不包含日志正文、账号、联系人、消息、路径或凭据。");
            return builder.ToString();
        }
    }

    internal sealed class ExportResult
    {
        internal string RelativePath;
        internal long Bytes;
    }

    internal static class DiagnosticService
    {
        internal static RetentionResult EnsureRetention(string root)
        {
            return LogRetention.Prune(root);
        }

        internal static DiagnosticPreview BuildPreview(string root)
        {
            if (root == null) throw new ArgumentNullException("root");
            var retention = LogRetention.Inspect(root);
            var files = retention.Files
                .Where(file => file.Disposition == RetentionDisposition.Owned)
                .Select(file => new DiagnosticFile
                {
                    Name = file.Name,
                    Bytes = file.Bytes,
                    LastWriteUtc = file.LastWriteUtc,
                    Expired = file.Expired
                })
                .ToArray();
            return new DiagnosticPreview
            {
                GeneratedUtc = DateTimeOffset.UtcNow,
                RetentionDays = RetentionPolicy.DefaultRetentionDays,
                Files = files,
                Retention = retention
            };
        }

        internal static ExportResult ExportConfirmed(string root, DiagnosticPreview preview)
        {
            if (root == null) throw new ArgumentNullException("root");
            if (preview == null) throw new ArgumentNullException("preview");
            string logs = LogRetention.ResolveLogsDirectory(root);
            if (logs == null) throw new InvalidOperationException("日志目录不可用、越界或不是应用自有目录。");

            string fileName = "diagnostics-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".zip";
            string output = Path.Combine(logs, fileName);
            using (var stream = File.Create(output))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, false, new UTF8Encoding(false)))
            {
                WriteEntry(archive, "diagnostic-preview.txt", preview.ToText());
                WriteEntry(archive, "manifest.txt", BuildManifest(preview));
            }
            return new ExportResult
            {
                RelativePath = "logs/" + fileName,
                Bytes = new FileInfo(output).Length
            };
        }

        private static void WriteEntry(ZipArchive archive, string name, string content)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                writer.Write(content);
        }

        private static string BuildManifest(DiagnosticPreview preview)
        {
            var builder = new StringBuilder();
            builder.AppendLine("manifest=" + DiagnosticPreview.Version);
            builder.AppendLine("generated_utc=" + preview.GeneratedUtc.ToString("o"));
            builder.AppendLine("retention_days=" + preview.RetentionDays);
            builder.AppendLine("logs_directory=" + preview.LogsDirectory);
            builder.AppendLine("owned=" + preview.Retention.OwnedCount);
            builder.AppendLine("expired=" + preview.Retention.ExpiredCount);
            builder.AppendLine("unknown=" + preview.Retention.UnknownCount);
            builder.AppendLine("out_of_bounds=" + preview.Retention.OutOfBoundsCount);
            builder.AppendLine("reparse_point=" + preview.Retention.ReparsePointCount);
            builder.AppendLine("age_unverifiable=" + preview.Retention.AgeUnverifiableCount);
            foreach (var file in preview.Files)
                builder.AppendLine("file=" + file.Name + "|bytes=" + file.Bytes +
                    "|last_write_utc=" + file.LastWriteUtc.ToString("o") + "|expired=" + file.Expired);
            return builder.ToString();
        }
    }
}
