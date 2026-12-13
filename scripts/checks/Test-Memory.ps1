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

static class MemoryChecks
{
    static int count;
    static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
        count++;
    }

    static int Main(string[] args)
    {
        try
        {
            byte[] sample = Encoding.UTF8.GetBytes("合成样本");
            byte[] encrypted = ProtectedData.Protect(sample, null, DataProtectionScope.CurrentUser);
            Check(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser).SequenceEqual(sample), "DPAPI");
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
