using System;
using System.Collections.Generic;

namespace IMHelper.Diagnostics
{
    internal static class RetentionPolicy
    {
        internal const int DefaultRetentionDays = 14;
        private static readonly DateTime AgeFloorUtc = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly HashSet<string> ExactLogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "observer.log",
            "observer-control.log",
            "replies.log",
            "sdk-control.log"
        };

        internal static bool Owns(string fileName)
        {
            if (String.IsNullOrWhiteSpace(fileName)) return false;
            if (ExactLogs.Contains(fileName)) return true;
            if (IsNumberedRotation(fileName, "observer.log")) return true;
            if (IsNumberedRotation(fileName, "replies.log")) return true;
            return IsDatedLog(fileName, "learning-");
        }

        internal static bool IsAgeVerifiable(DateTime lastWriteUtc, DateTime nowUtc)
        {
            return lastWriteUtc >= AgeFloorUtc && lastWriteUtc <= nowUtc.AddDays(1);
        }

        internal static bool IsExpired(DateTime lastWriteUtc, DateTime nowUtc)
        {
            return IsAgeVerifiable(lastWriteUtc, nowUtc) &&
                lastWriteUtc < nowUtc.AddDays(-DefaultRetentionDays);
        }

        private static bool IsNumberedRotation(string fileName, string stem)
        {
            string prefix = stem + ".";
            if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string suffix = fileName.Substring(prefix.Length);
            int number;
            return Int32.TryParse(suffix, out number) && number >= 1 && number <= 99;
        }

        private static bool IsDatedLog(string fileName, string prefix)
        {
            const string suffix = ".log";
            if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
            int digitCount = fileName.Length - prefix.Length - suffix.Length;
            if (digitCount != 8) return false;
            for (int index = 0; index < digitCount; index++)
                if (!Char.IsDigit(fileName[prefix.Length + index])) return false;
            return true;
        }
    }
}
