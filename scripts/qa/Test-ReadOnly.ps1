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
    $files = @('observer/Timeline.cs','observer/Windows/Sidebar.cs','observer/Host.cs','observer/Watch.cs',
        'observer/Windows/Desktop.cs','observer/Windows/Weixin.cs')
    & git -C $root archive --format=zip "--output=$zip" $revision -- @files
    if ($LASTEXITCODE) { throw 'archive' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $build)
    $sources = @($files[0..1] | ForEach-Object { Join-Path $build $_ })
    foreach ($file in $files[2..3]) {
        $path = Join-Path $build $file
        $copy = Join-Path $build (Split-Path -Leaf $file)
        [IO.File]::WriteAllText($copy, [IO.File]::ReadAllText($path).Replace('DateTime.UtcNow','ReplayClock.UtcNow'))
        $sources += $copy
    }
    $desktop = [IO.File]::ReadAllLines((Join-Path $build $files[4]))
    $windows = [IO.File]::ReadAllLines((Join-Path $build $files[5]))
    $safe = Join-Path $build 'WindowLogic.cs'
    $subset = @($desktop[0..3]) + $windows[1] + $windows[3] + $windows[6..35] +
        'internal sealed partial class Weixin : IWindowSource {' + $windows[38..46] + '}' +
        'internal static partial class Desktop {' + $desktop[44..64] + '}'
    [IO.File]::WriteAllLines($safe, [string[]]$subset)
    $sources += $safe
    $sources += @('ReadOnlyChecks.cs','ReplayDesktop.cs','WindowChecks.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
    Write-Result 'clock=synthetic desktop=synthetic ocr=synthetic extract=Desktop:45-65,Weixin:7-36+39-47'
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
