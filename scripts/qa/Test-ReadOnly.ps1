#requires -Version 5.1
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$revision = '45bb1cc5a48fa3befd28cf518b1fb8cca5343726'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$run = '{0:yyyyMMdd-HHmmss-fff}-{1}' -f [DateTime]::Now, $PID
$build = Join-Path $root ".codex/qa/$run"
$log = Join-Path $root "logs/qa-readonly-$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))

function Write-Result([string]$Message) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $Message
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}

try {
    Write-Result "revision=$revision ps=$($PSVersionTable.PSVersion) os=$([Environment]::OSVersion.Version) log=qa-readonly-$run.log"
    [void][IO.Directory]::CreateDirectory($build)
    $zip = Join-Path $build 'source.zip'
    $files = @('observer/Timeline.cs')
    & git -C $root archive --format=zip "--output=$zip" $revision -- @files
    if ($LASTEXITCODE) { throw 'archive' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $build)
    $sources = @($files | ForEach-Object { Join-Path $build $_ })
    $sources += Join-Path $PSScriptRoot 'ReadOnlyChecks.cs'
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $exe = Join-Path $build 'Replay.exe'
    & "$framework/csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /warnaserror "/out:$exe" @sources |
        ForEach-Object { Write-Result $_ }
    if ($LASTEXITCODE) { throw 'compile' }
    & $exe | ForEach-Object { Write-Result $_ }
    $result = $LASTEXITCODE
    if ($result -notin @(0, 2)) { throw 'replay' }
    Write-Result "completed exit=$result"
    exit $result
} catch {
    Write-Result "infrastructure_error line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    throw
}
