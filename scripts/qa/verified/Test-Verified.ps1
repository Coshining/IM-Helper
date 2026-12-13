#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
$revision = '907b9c09cbc0997136cd6f2ebffea198479948a7'
$run = '{0:yyyyMMdd-HHmmss-fff}-{1}' -f [DateTime]::Now, $PID
$out = Join-Path $root ".codex/qa/$run"
$log = Join-Path $root "logs/qa-verified-$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))
function Report([string]$message) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $message
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}
try {
    Report "revision=$revision ps=$($PSVersionTable.PSVersion) log=qa-verified-$run.log"
    [void][IO.Directory]::CreateDirectory($out)
    $names = @('Timeline','App/Ports','WeixinAdapter/Evidence','Decisions/Desktop/WritePort',
        'Decisions/Contracts','Decisions/Policy','Decisions/DecisionEngine','Decisions/Vault',
        'Decisions/ReviewFlow','Decisions/Submission','Memory/Context','Memory/History','Memory/Identity',
        'Memory/MemoryService','Memory/Messages','Memory/Profile','Memory/Vault',
        'Memory/Desktop/DesktopArchive','Memory/Desktop/MemoryBridge')
    $paths = @($names | ForEach-Object { "observer/$_.cs" })
    $zip = Join-Path $out 'verified.zip'
    & git -C $root archive --format=zip "--output=$zip" $revision -- @paths
    if ($LASTEXITCODE) { throw 'archive' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $out)
    $files = @($paths | ForEach-Object { Join-Path $out $_ })
    $bridge = Join-Path $out 'observer/Memory/Desktop/MemoryBridge.cs'
    $source = [IO.File]::ReadAllText($bridge)
    $call = 'archive.Service.Merge(archive.Chat, turn.Baseline ? Capture.Baseline : Capture.Live, true, observations)'
    if (!$source.Contains($call)) { throw 'merge instrumentation' }
    [IO.File]::WriteAllText($bridge, $source.Replace($call, "RoundChecks.Record($call)"))
    $files += Join-Path $PSScriptRoot 'RoundChecks.cs'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe = Join-Path $out 'Rounds.exe'
    & $compiler /nologo /codepage:65001 /target:exe /platform:x64 /warnaserror /define:IMHELPER_APP `
        /r:System.Runtime.Serialization.dll /r:System.Security.dll "/out:$exe" @files | ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'compile' }
    & $exe | ForEach-Object { Report $_ }
    $result = $LASTEXITCODE
    if ($result -notin @(0,2)) { throw 'round replay' }
    Report "completed exit=$result"
    exit $result
} catch {
    Report "infrastructure_error line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    throw
}
