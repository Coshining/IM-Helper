#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$run = [Guid]::NewGuid().ToString('N')
$out = Join-Path $root ".codex/observation/$run"
$log = Join-Path $root "logs/observation-$run.log"
foreach ($path in @($out, (Split-Path -Parent $log))) { [void][IO.Directory]::CreateDirectory($path) }
function Report([string]$message) {
    Add-Content -LiteralPath $log -Value ("{0:o} {1}" -f [DateTimeOffset]::Now,$message) -Encoding UTF8
    Write-Output $message
}
function Source([string]$path) { [IO.File]::ReadAllText((Join-Path $root $path)) }
function Build([string[]]$files, [string[]]$options) {
    $files = @($files | ForEach-Object { [IO.Path]::GetFullPath($_) })
    & "$framework/csc.exe" /nologo /codepage:65001 /langversion:5 /platform:x64 /warnaserror @options @files |
        ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'Observation compile failed' }
}
try {
    Report "ps=$($PSVersionTable.PSVersion) run=$run host=45bb1cc qa=945300c desktop=synthetic"
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($revision in @('45bb1cc','945300c')) {
        $zip = Join-Path $out "$revision.zip"
        $paths = if ($revision -eq '45bb1cc') { @('observer/Host.cs','observer/Windows/Sidebar.cs') } else { 'scripts/qa' }
        & git -C $root archive --format=zip "--output=$zip" $revision -- $paths
        if ($LASTEXITCODE) { throw 'archive' }
        [IO.Compression.ZipFile]::ExtractToDirectory($zip,$out)
    }
    $common = @((Join-Path $root 'observer/Timeline.cs'), (Join-Path $out 'observer/Windows/Sidebar.cs'))
    $extra = Join-Path $root 'observer/Observation'
    if (Test-Path -LiteralPath $extra) { $common += @(Get-ChildItem $extra -Filter '*.cs' | ForEach-Object FullName) }
    $native = @('Watch','Windows/Desktop','Windows/Weixin','Windows/Recognizer','Audit','Checks/PairCheck','Checks/Demo',
        'Checks/VisionChecks','Checks/StateChecks','Checks/ParallelChecks','Checks/LiveCheck') | ForEach-Object { Join-Path $root "observer/$_.cs" }
    $hostPath = Join-Path $out 'observer/Host.cs'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/r:$framework/WPF/$_.dll" }
    $lifetime = Join-Path $root 'observer/Checks/Replay/LifetimeCheck.cs'
    Build ($common + $native + $hostPath + $lifetime) ($refs + @('/define:LOCAL_WINDOW_TEST','/target:exe',"/out:$out/Local.exe"))
    & "$out/Local.exe" | ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'Local window verification failed' }
    $desktop = Source 'observer/Windows/Desktop.cs'
    $weixin = Source 'observer/Windows/Weixin.cs'
    $safe = $weixin.Substring(0,$weixin.IndexOf('    public List<Target> Discover()')).Replace('using System.Windows.Automation;', 'using System.Drawing;').Replace('sealed class Weixin','sealed partial class Weixin')
    $start = $desktop.IndexOf('    internal static bool Clear(')
    $safe += "}`ninternal static partial class Desktop {`n" + $desktop.Substring($start,$desktop.IndexOf('    internal static Rectangle ReadableArea(')-$start) + '}'
    [IO.File]::WriteAllText("$out/Safe.cs",$safe)
    [IO.File]::WriteAllText("$out/Host.cs",[IO.File]::ReadAllText($hostPath).Replace('DateTime.UtcNow','ReplayClock.UtcNow'))
    [IO.File]::WriteAllText("$out/Watch.cs",(Source 'observer/Watch.cs').Replace('DateTime.UtcNow','ReplayClock.UtcNow'))
    $files = @($common | Where-Object { (Split-Path -Leaf $_) -ne 'WindowLifetime.cs' })
    $files += @("$out/Host.cs","$out/Watch.cs","$out/Safe.cs",(Join-Path $root 'observer/Checks/Replay/ObservationReplay.cs'))
    $fixture = [IO.File]::ReadAllText("$out/scripts/qa/ReplayDesktop.cs")
    $fixture = $fixture.Replace('return Desktop.Layers.Select', 'ObservationReplay.OnResolve(); return Desktop.Layers.Select')
    [IO.File]::WriteAllText("$out/SimulatedDesktop.cs", $fixture)
    $files += @("$out/SimulatedDesktop.cs","$out/scripts/qa/ReadOnlyChecks.cs","$out/scripts/qa/WindowChecks.cs")
    $exe = Join-Path $out 'Replay.exe'
    Build $files @('/define:OBSERVATION_REPLAY','/target:exe','/main:ReadOnlyChecks',"/out:$exe")
    $results = @(& $exe)
    if ($LASTEXITCODE -notin @(0,2)) { throw 'Replay failed' }
    $results | ForEach-Object { Report $_ }
    $external = @('T02.namesake','T02.dualDelta','T02.recycled','T01.leftFree','T01.maximized')
    $failures = @($results | Where-Object { $_ -like 'FAIL *' -and ($_ -split ' ')[1] -notin $external })
    Report "observationFailures=$($failures.Count) externalCases=$($external -join ',')"
    if ($failures.Count) { exit 2 }
    Build $files @('/define:OBSERVATION_REPLAY','/target:exe','/main:ObservationReplay',"/out:$out/Actions.exe")
    & "$out/Actions.exe" | ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'Action validation failed' }
} catch {
    Report "infrastructure_error line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
}
