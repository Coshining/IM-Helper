#requires -Version 5.1
[CmdletBinding()]
param([switch]$LocalWindow)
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
    Report "ps=$($PSVersionTable.PSVersion) run=$run host=f108a74 qa=9af87e7 localWindow=$LocalWindow"
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($revision in @('f108a74','9af87e7','bab0981')) {
        $zip = Join-Path $out "$revision.zip"
        $paths = if ($revision -eq 'f108a74') { @('observer/Host.cs','observer/Windows/Sidebar.cs','observer/Audit.cs') } else { 'scripts/qa' }
        if ($revision -eq 'bab0981') { $paths = 'observer/App/Ports.cs' }
        & git -C $root archive --format=zip "--output=$zip" $revision -- $paths
        if ($LASTEXITCODE) { throw 'archive' }
        [IO.Compression.ZipFile]::ExtractToDirectory($zip,$out)
    }
    $common = @((Join-Path $root 'observer/Timeline.cs'), (Join-Path $out 'observer/Windows/Sidebar.cs'))
    $ports = [IO.File]::ReadAllText("$out/observer/App/Ports.cs")
    $scope = $ports.Substring($ports.IndexOf('namespace IMHelper.App'),$ports.IndexOf('internal sealed class DesktopTurn')-$ports.IndexOf('namespace IMHelper.App'))
    $identity = $ports.Substring($ports.IndexOf('internal sealed class VerifiedIdentity'),$ports.IndexOf('internal sealed class ObservedChat')-$ports.IndexOf('internal sealed class VerifiedIdentity'))
    [IO.File]::WriteAllText("$out/Scope.cs","using System; using System.Threading;`n$scope$identity}")
    $common += "$out/Scope.cs"
    $extra = Join-Path $root 'observer/Observation'
    if (Test-Path -LiteralPath $extra) { $common += @(Get-ChildItem $extra -Filter '*.cs' | ForEach-Object FullName) }
    $native = @('Watch','Windows/Desktop','Windows/Weixin','Windows/Recognizer','Checks/PairCheck','Checks/Demo',
        'Checks/VisionChecks','Checks/StateChecks','Checks/ParallelChecks','Checks/LiveCheck') | ForEach-Object { Join-Path $root "observer/$_.cs" }
    $native += Join-Path $out 'observer/Audit.cs'
    $hostPath = Join-Path $out 'observer/Host.cs'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/r:$framework/WPF/$_.dll" }
    $lifetime = Join-Path $root 'observer/Checks/Replay/LifetimeCheck.cs'
    Build ($common + $native + $hostPath + $lifetime) ($refs + @('/define:LOCAL_WINDOW_TEST','/target:exe',"/out:$out/Local.exe"))
    if ($LocalWindow) {
        & "$out/Local.exe" | ForEach-Object { Report $_ }
        if ($LASTEXITCODE) { throw 'Local window verification failed' }
    }
    $desktop = Source 'observer/Windows/Desktop.cs'
    $weixin = Source 'observer/Windows/Weixin.cs'
    $safe = $weixin.Substring(0,$weixin.IndexOf('    public List<Target> Discover()')).Replace('using System.Windows.Automation;', 'using System.Drawing;').Replace('sealed class Weixin','sealed partial class Weixin')
    $start = $desktop.IndexOf('    internal static bool Clear(')
    $safe += "}`ninternal static partial class Desktop {`n" + $desktop.Substring($start,$desktop.IndexOf('    internal static Rectangle ReadableArea(')-$start) + '}'
    [IO.File]::WriteAllText("$out/Safe.cs",$safe)
    $hostSource = [IO.File]::ReadAllText($hostPath).Replace('DateTime.UtcNow','ReplayClock.UtcNow')
    [IO.File]::WriteAllText("$out/Host.cs",$hostSource.Replace('System.Windows.Forms.Timer','OfflineTimer'))
    [IO.File]::WriteAllText("$out/Watch.cs",(Source 'observer/Watch.cs').Replace('DateTime.UtcNow','ReplayClock.UtcNow'))
    $files = @($common | Where-Object { (Split-Path -Leaf $_) -ne 'WindowLifetime.cs' })
    $files += @("$out/Host.cs","$out/Watch.cs","$out/Safe.cs",(Join-Path $root 'observer/Checks/Replay/ObservationReplay.cs'),
        (Join-Path $root 'observer/Checks/Replay/DailyReplay.cs'),
        (Join-Path $root 'observer/Checks/StateChecks.cs'))
    $life = Source 'observer/Observation/WindowLifetime.cs'
    $start = $life.IndexOf('[DllImport(')
    $life = $life.Remove($start, $life.IndexOf('private readonly Target target;') - $start)
    $life = $life.Replace('sealed class WindowLifetime','sealed partial class WindowLifetime')
    [IO.File]::WriteAllText("$out/Lifetime.cs",$life.Replace('Process.GetProcessById(pid)','SyntheticProcess.From(pid)'))
    $files += @("$out/Lifetime.cs","$out/scripts/qa/OfflineTimer.cs")
    $fixture = [IO.File]::ReadAllText("$out/scripts/qa/ReplayDesktop.cs")
    $fixture = $fixture.Replace('pid, kind, caption);','pid, kind, caption, pid + 1000, pid + 10);')
    $fixture = $fixture.Replace('private static void GetWindowThreadProcessId','internal static int GetWindowThreadProcessId')
    $fixture = $fixture.Replace('pid = Find(handle).Target.Pid;', 'pid = Find(handle).Target.Pid; return Find(handle).Target.ThreadId;')
    $fixture = $fixture.Replace('return Desktop.Layers.Select', 'ObservationReplay.OnResolve(); return Desktop.Layers.Select')
    [IO.File]::WriteAllText("$out/SimulatedDesktop.cs", $fixture)
    $files += @("$out/SimulatedDesktop.cs","$out/scripts/qa/ReadOnlyChecks.cs","$out/scripts/qa/WindowChecks.cs")
    foreach ($file in $files) {
        if ([IO.File]::ReadAllText($file) -match 'DllImport|CopyFromScreen|Process\.(Start\b|GetProcessById)|GetProcessesByName|AutomationElement|System\.Windows\.Forms\.Timer|Clipboard|PeekMessage') {
            throw 'Native dependency in replay'
        }
    }
    $exe = Join-Path $out 'Replay.exe'
    Build $files @('/define:OBSERVATION_REPLAY,LIFETIME','/target:exe','/main:ReadOnlyChecks',"/out:$exe")
    $results = @(& $exe)
    if ($LASTEXITCODE -notin @(0,2)) { throw 'Replay failed' }
    $results | ForEach-Object { Report $_ }
    $legacy = @('T08.append','T08.rescan','T08.direction','T08.shift','T08.steady','T02.dualDelta','T01.maximized')
    $failures = @($results | Where-Object { $_ -like 'FAIL *' -and ($_ -split ' ')[1] -notin $legacy })
    $unsafe = @($results | Where-Object { $_ -match ' T08\.(append|rescan|direction|shift) ' -and $_ -notmatch ' actual=0/True ' })
    Report "legacyDifferences=$($legacy -join ',') unexpected=$($failures.Count) unsafe=$($unsafe.Count)"
    $cases = @($results -match '^(PASS|FAIL) T\d+\.' | ForEach-Object { ($_ -split ' ')[1] } | Sort-Object -Unique)
    if ($failures.Count -or $unsafe.Count -or $cases.Count -ne 45 -or
        !($results -match ' T02.dualDelta .*first=0 second=0') -or !($results -match ' T08.steady scans=10 lastDelta=0 count=2')) { exit 2 }
    Build $files @('/define:OBSERVATION_REPLAY,LIFETIME','/target:exe','/main:ObservationReplay',"/out:$out/Actions.exe")
    & "$out/Actions.exe" | ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'Action validation failed' }
} catch {
    Report "infrastructure_error line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
}
