using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IMHelper.Moments;

namespace IMHelper.Moments
{
    internal enum DataProtectionScope { CurrentUser }

    internal static class ProtectedData
    {
        internal static byte[] Protect(byte[] bytes, byte[] entropy, DataProtectionScope scope)
        {
            return entropy.Concat(bytes).ToArray();
        }

        internal static byte[] Unprotect(byte[] bytes, byte[] entropy, DataProtectionScope scope)
        {
            if (!bytes.Take(entropy.Length).SequenceEqual(entropy)) throw new InvalidDataException();
            return bytes.Skip(entropy.Length).ToArray();
        }
    }
}

public static partial class Replay
{
    static readonly DateTime Noon = new DateTime(2026, 5, 1, 12, 0, 0);
    static readonly Entry Base = new Entry(Noon, "甲", "旧店收银", "今天 10:00", stable: "old");
    static readonly List<string> Results = new List<string>();
    static string data;

    static void Check(string key, bool valid, string detail = "")
    {
        Results.Add(((valid ? "PASS " : "FAIL ") + key + " " + detail).TrimEnd());
    }

    static void Scenario(string name, Action test)
    {
        try { test(); }
        catch (Exception error) { Results.Add("ERROR " + name + " " + error.GetBaseException().GetType().Name); }
    }

    public static string[] Run()
    {
        var run = new DirectoryInfo(Path.GetDirectoryName(typeof(Replay).Assembly.Location));
        Guid id;
        if (!Guid.TryParseExact(run.Name, "N", out id) || run.Parent.Name != "logs" ||
            run.Parent.Parent.Name != "qa-moments") throw new InvalidOperationException();
        data = Path.Combine(run.FullName, "synthetic");
        if (Directory.Exists(data)) throw new InvalidOperationException();
        Scenario("T16.increment", Increment);
        Scenario("T16.gap", Gap);
        Scenario("T16.repeat", Repeat);
        Scenario("T17.gate", Handoff);
        Scenario("T17.suggestion", Suggestion);
        Scenario("T24.intent", IntentCases);
        Scenario("T24.copy", Copy);
        Scenario("T25.offline", Offline);
        Scenario("T25.coverage", Coverage);
        Scenario("T25.accounts", Accounts);
        return Results.ToArray();
    }

    static Rules Enabled()
    {
        return new Rules { Enabled = true, Notify = true, Analyze = true, Follow = new[] { "甲" },
            Words = new[] { "收银", "新店" }, Exclude = new[] { "乙" }, Blocked = new[] { "广告" } };
    }

    static Book Start(DateTime time, Rules rules = null, string account = "A")
    {
        var book = new Book();
        book.Configure(rules ?? Enabled(), time);
        book.RecordOwner(account);
        Scan(book, time, Base);
        return book;
    }

    static void Scan(Book book, DateTime when, params Entry[] items)
    {
        var round = new Round(book, when);
        round.Page(items);
        round.Apply(book);
    }

    static Entry Item(string id, string text = "求推荐收银系统", string author = "甲")
    {
        return new Entry(Noon, author, text, "今天 11:59", stable: id);
    }

    static Book Restart(Book book, string folder, string account = "A")
    {
        var root = Path.Combine(data, folder);
        using (var save = new Vault(root, account)) save.Write(book);
        using (var load = new Vault(root, account)) return load.Read();
    }
}
