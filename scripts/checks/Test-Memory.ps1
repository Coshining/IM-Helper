#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$logs = Join-Path $root 'logs'
$bin = Join-Path $root '.codex/memory-checks'
foreach ($dir in @($logs, $bin)) { [void][IO.Directory]::CreateDirectory($dir) }
$log = Join-Path $logs 'memory-checks.log'
$clock = [Diagnostics.Stopwatch]::StartNew()
function Write-Count([string]$state, [int]$count) {
    $line = '{0:o} memory {1} checks={2} ms={3}' -f [DateTimeOffset]::Now,$state,$count,$clock.ElapsedMilliseconds
    Add-Content -LiteralPath $log -Value $line -Encoding UTF8
    Write-Output $line
}
Write-Count 'start' 0
$checks = @'
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using IMHelper.Memory;

static class MemoryChecks
{
    static int count;
    static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
        count++;
    }

    static readonly ChatScope direct = new ChatScope("demo", "account-a", ChatKind.Direct);
    static readonly WindowRef first = new WindowRef("instance", "batch", 1);
    static readonly WindowRef second = new WindowRef("instance", "batch", 2);
    static void Reject(Action action, string label)
    {
        try { action(); }
        catch (InvalidOperationException) { Check(true, label); return; }
        throw new Exception(label);
    }

    static void Identity(string path)
    {
        string key;
        using (var service = new MemoryService(path, true))
        {
            var one = service.Bind(first, direct, "同名");
            var two = service.Bind(second, direct, "同名", "id-1", true);
            Check(one.NeedsConfirmation && two.NeedsConfirmation && one.Key != two.Key, "temporary");
            Reject(() => service.ExportEncrypted(one), "no transient export");
            Check(!Directory.GetFiles(path,"*.imh",SearchOption.AllDirectories).Any(), "no writes");
            var confirmed = service.Confirm(one, "id-1");
            key = confirmed.Key;
            var other = service.Confirm(two, "id-2");
            Check(!service.IsCurrent(one) && key != other.Key, "same name");
            Reject(() => service.Confirm(one,"id-2"), "late confirm");
            var account = service.Bind(new WindowRef("new", "new", 2), new ChatScope("demo","b",ChatKind.Direct),"同名","id-1");
            Check(!service.IsCurrent(other) && account.Key != key, "reuse and accounts");
            var group = service.Bind(second, new ChatScope("demo","account-a",ChatKind.Group),"同名","id-1");
            Check(group.Key != key, "group key");
            service.Delete(group);
            var bytes = service.ExportEncrypted(confirmed);
            Check(!Encoding.UTF8.GetString(bytes).Contains("同名") && !Encoding.Unicode.GetString(bytes).Contains("同名"), "encrypted");
            service.SetPersistence(false);
            Check(!service.IsCurrent(confirmed) && !service.Bind(first,direct,"同名","id-1").Persistent, "disable");
        }
        using (var service = new MemoryService(path, true))
        {
            var pending = service.Bind(first, direct, "改名", "id-1");
            Check(pending.NeedsConfirmation && !pending.Persistent, "rename");
            var renamed = service.Confirm(pending,"id-1");
            var other = service.Bind(second,direct,"改名","id-1");
            Check(renamed.Key == key && other.Key == key, "restart");
            service.Delete(renamed);
            Check(!service.IsCurrent(other) && !Directory.GetFiles(path,key+".imh",SearchOption.AllDirectories).Any(), "erase");
            Reject(() => service.ExportEncrypted(other), "stale export");
        }
    }

    static int Main(string[] args)
    {
        try
        {
            byte[] sample = Encoding.UTF8.GetBytes("合成样本");
            byte[] encrypted = ProtectedData.Protect(sample, null, DataProtectionScope.CurrentUser);
            Check(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser).SequenceEqual(sample), "DPAPI");
            Identity(args[0]);
            Console.WriteLine(count);
            return 0;
        }
        catch (Exception failure)
        {
            Console.WriteLine(failure.GetType().Name + ": " + failure.Message + "\n" + failure.StackTrace);
            return 1;
        }
    }
}
'@
try {
    $entry = Join-Path $bin 'MemoryChecks.cs'
    $exe = Join-Path $bin 'MemoryChecks.exe'
    Set-Content -LiteralPath $entry -Value $checks -Encoding UTF8
    $source = Join-Path $root 'observer/Memory'
    $files = @($entry)
    if (Test-Path -LiteralPath $source) {
        $files += @(Get-ChildItem -LiteralPath $source -Filter '*.cs' -File -Recurse | ForEach-Object FullName)
    }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $compiler /nologo /codepage:65001 /langversion:5 /platform:x64 /warnaserror "/out:$exe" @files
    if ($LASTEXITCODE) { throw 'Memory build failed' }
    $data = Join-Path $bin ([Guid]::NewGuid().ToString('N'))
    $result = & $exe $data
    if ($LASTEXITCODE) { throw ($result -join "`n") }
    Write-Count 'pass' ([int]$result)
} catch {
    Write-Count 'fail' 0
    throw
}
