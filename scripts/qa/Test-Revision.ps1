#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{7,40}$')][string]$Revision)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$suite = '945300c0748502e2e1f1e7cb813a64e49814a80b'
$run = '{0:yyyyMMdd-HHmmss-fff}-{1}' -f [DateTime]::Now, $PID
$out = Join-Path $root ".codex/qa/$run"
$log = Join-Path $root "logs/qa-revision-$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))

function Report([string]$message) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $message
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}

function Export-Commit([string]$hash, [string[]]$files) {
    $zip = Join-Path $out "$hash.zip"
    & git -C $root archive --format=zip "--output=$zip" $hash -- @files
    if ($LASTEXITCODE) { throw 'archive' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $out)
}

function Source([string]$file) { [IO.File]::ReadAllText((Join-Path $out $file)) }
function Section([string]$text, [string]$start, [string]$end) {
    $offset = $text.IndexOf($start, [StringComparison]::Ordinal)
    $limit = $text.IndexOf($end, [StringComparison]::Ordinal)
    if ($offset -lt 0 -or $limit -le $offset) { throw "Missing source boundary: $start" }
    return $text.Substring($offset, $limit - $offset)
}

try {
    Report "requested=$Revision suite=$suite ps=$($PSVersionTable.PSVersion) log=qa-revision-$run.log"
    $commit = & git -C $root rev-parse --verify "$Revision^{commit}"
    if ($LASTEXITCODE -or $commit -notmatch '^[0-9a-f]{40}$') { throw 'commit' }
    Report "revision=$commit desktop=synthetic clock=synthetic ocr=synthetic"
    [void][IO.Directory]::CreateDirectory($out)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Export-Commit $suite @('scripts/qa/ReadOnlyChecks.cs','scripts/qa/WindowChecks.cs','scripts/qa/ReplayDesktop.cs')
    Export-Commit $commit @('observer/Timeline.cs','observer/Windows/Sidebar.cs','observer/Host.cs',
        'observer/Watch.cs','observer/Windows/Desktop.cs','observer/Windows/Weixin.cs')

    $parts = @('observer/Timeline.cs','observer/Windows/Sidebar.cs','scripts/qa/ReadOnlyChecks.cs',
        'scripts/qa/WindowChecks.cs','scripts/qa/ReplayDesktop.cs')
    foreach ($name in @('Host.cs','Watch.cs')) {
        $text = (Source "observer/$name").Replace('DateTime.UtcNow','ReplayClock.UtcNow')
        $text = $text.Replace('System.Windows.Forms.Timer','OfflineTimer')
        [IO.File]::WriteAllText((Join-Path $out $name), $text)
        $parts += $name
    }
    $window = Section (Source 'observer/Windows/Weixin.cs') 'internal enum Kind' 'public List<Target> Discover()'
    $clear = Section (Source 'observer/Windows/Desktop.cs') 'internal static bool Clear(' 'internal static Rectangle ReadableArea('
    $safe = "using System; using System.Collections.Generic; using System.Drawing; using System.Linq;`n" +
        $window.Replace('sealed class Weixin','sealed partial class Weixin') + "}`ninternal static partial class Desktop {`n$clear}"
    [IO.File]::WriteAllText((Join-Path $out 'WindowLogic.cs'), $safe)
    $parts += 'WindowLogic.cs'
    $files = @($parts | ForEach-Object { Join-Path $out $_ })
    $files += Join-Path $PSScriptRoot 'OfflineTimer.cs'
    foreach ($file in $files) {
        if ([IO.File]::ReadAllText($file) -match 'DllImport|CopyFromScreen|Process\.Start|GetProcessesByName|AutomationElement|System\.Windows\.Forms\.Timer') {
            throw 'Unexpected native dependency'
        }
    }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe = Join-Path $out 'Regression.exe'
    & $compiler /nologo /codepage:65001 /target:exe /platform:x64 /warnaserror "/out:$exe" @files |
        ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'compile' }
    $lines = @(& $exe)
    $result = $LASTEXITCODE
    $lines | ForEach-Object { Report $_ }
    $cases = @($lines | Where-Object { $_ -match '^(PASS|FAIL) T(01|02|08)\.' } | ForEach-Object { ($_ -split ' ')[1] })
    if ($result -notin @(0,2) -or $cases.Count -ne 45 -or @($cases | Sort-Object -Unique).Count -ne 45) {
        throw 'Incomplete original suite'
    }
    Report "completed original=45 exit=$result"
    exit $result
} catch {
    Report "infrastructure_error line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    throw
}
