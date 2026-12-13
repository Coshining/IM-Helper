#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Start','Stop','Build','AppCheck','Test','Discover','Sample','LiveCheck','Status')][string]$Action = 'Start',
    [ValidateSet('App','Demo','Assistant','Weixin','PairCheck')][string]$Mode = 'App',
    [switch]$AllowVisibleChats,
    [ValidatePattern('^[0-9a-fA-F]{7,40}$')][string]$Revision
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logs = Join-Path $root 'logs'
$bin = Join-Path $root '.codex/observer'
$runtimeRoot = $root
if ($Action -eq 'AppCheck') {
    $runtimeRoot = Join-Path $bin ('app-check-' + [Guid]::NewGuid().ToString('N'))
    $logs = Join-Path $runtimeRoot 'logs'
}
$exe = Join-Path $bin 'Observer.exe'
foreach ($dir in @($logs, $bin)) { [void][IO.Directory]::CreateDirectory($dir) }

function Write-State([string]$Message) {
    $entry = '{0:o} {1} {2}' -f [DateTimeOffset]::Now, $Action, $Message
    Add-Content -LiteralPath (Join-Path $logs 'observer-control.log') -Value $entry -Encoding UTF8
    Write-Output $entry
}

function Get-ReaderCount {
    $readers = @(Get-CimInstance Win32_Process -Filter "Name='python.exe'" | Where-Object {
        $_.CommandLine -like '*plugins\weixin\reader.py*'
    })
    return $readers.Count
}

function Build-Observer {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object {
        '/r:' + (Join-Path $framework "WPF/$_.dll")
    }
    $refs += @('System.Security','System.Runtime.Serialization','System.IO.Compression',
        'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
    $tree = $root
    $output = $exe
    if ($Revision) {
        $commit = & git rev-parse --verify "$Revision^{commit}"
        if ($LASTEXITCODE -or $commit -notmatch '^[a-f0-9]{40}$') { throw 'Invalid revision' }
        $tree = Join-Path $bin ([Guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($tree)
        $zip = Join-Path $tree 'observer.zip'
        & git archive --format=zip "--output=$zip" $commit -- observer scripts/app
        if ($LASTEXITCODE) { throw 'Archive failed' }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $tree)
        $output = Join-Path $tree 'Observer.exe'
        $script:exe = $output
        Write-State "fixed=$commit"
    } else { Write-State 'source=worktree' }
    $sources = @(Get-ChildItem -Path (Join-Path $tree 'observer') -Filter '*.cs' -Recurse -File | ForEach-Object FullName)
    if ($Action -eq 'AppCheck') {
        $sources += Join-Path $tree 'scripts/app/DesktopCheck.cs'
        $refs += '/define:APP_CHECK'
    }
    $response = Join-Path $tree 'sources.rsp'
    if (!$Revision) { $response = Join-Path $bin 'sources.rsp' }
    [IO.File]::WriteAllLines($response, [string[]]@($sources | ForEach-Object { '"' + $_ + '"' }), [Text.Encoding]::UTF8)
    $diagnostics = @(& "$framework/csc.exe" /nologo /define:IMHELPER_APP /langversion:5 /codepage:65001 /target:winexe /platform:x64 /warnaserror "/out:$output" @refs "@$response")
    foreach ($line in $diagnostics) {
        if ($line -match '^.*(observer[\\/][a-zA-Z0-9_.\\/-]+\.cs\(\d+,\d+\)).*?\b(CS\d{4})\b') {
            Write-State "compiler=$($Matches[2]) source=$($Matches[1])"
        } elseif ($line -match '\b(CS\d{4})\b') { Write-State "compiler=$($Matches[1])" }
    }
    Write-Output $diagnostics
    if ($LASTEXITCODE) { throw 'Observer build failed' }
}

Push-Location $root
try {
    Write-State 'request'
    if ($Revision -and $Action -notin 'Build','AppCheck') { throw 'Revision supports only Build or AppCheck' }
    $running = @(Get-Process -Name Observer -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
    if ($Action -eq 'Status') { Write-State "running=$($running.Count) readers=$(Get-ReaderCount)"; return }
    if ($Action -eq 'Stop') {
        if ($running.Count) {
            $signal = [Threading.EventWaitHandle]::OpenExisting('Local\IMHelper.ReadOnly.Stop')
            try { [void]$signal.Set() } finally { $signal.Dispose() }
            foreach ($app in $running) {
                if (-not $app.WaitForExit(15000)) { throw 'Stop timed out' }
            }
        }
        Write-State "stopped readers=$(Get-ReaderCount)"
        return
    }
    if ($running.Count) { throw 'Stop the current observer first' }
    if ($Action -eq 'Start' -and $Mode -notin 'App','Demo' -and -not $AllowVisibleChats) {
        throw 'Local visible chat OCR requires -AllowVisibleChats'
    }
    Build-Observer
    if ($Action -eq 'Build') { Write-State 'built'; return }
    if ($Action -in 'Test','Sample','LiveCheck' -or ($Action -eq 'Start' -and $Mode -ne 'App')) {
        $env:IMHELPER_UV = (Get-Command uv.exe).Source
        $check = if ($Action -eq 'Test') { 'Vision' } else { 'Runtime' }
        & powershell.exe -NoProfile -NonInteractive -File scripts/Test-WeixinProviders.ps1 -Mode $check
        if ($LASTEXITCODE) { throw 'Provider check failed' }
    }
    $argument = if ($Action -eq 'Start') { $Mode } else { $Action }
    $proc = Start-Process -FilePath $exe -WorkingDirectory $runtimeRoot -ArgumentList $argument -WindowStyle Hidden -PassThru
    if ($Action -eq 'Start') {
        if ($proc.WaitForExit(900)) { throw 'Observer exited early' }
        Write-State "started mode=$Mode"
    } else {
        $proc.WaitForExit()
        Get-Content -LiteralPath (Join-Path $logs 'observer.log') -Encoding UTF8 -Tail 1
        if ($proc.ExitCode -ne 0) { throw 'Check failed; see logs/observer.log' }
        Write-State 'finished'
    }
} catch {
    Write-State "failed line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
} finally {
    Pop-Location
}
