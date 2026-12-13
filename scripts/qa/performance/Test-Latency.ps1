#requires -Version 5.1
[CmdletBinding()]
param([ValidateSet('Observation','Desktop','All')][string]$Part = 'All', [switch]$Smoke)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
$sha = '784c5a0626e5239010ec185cae4a7da89c3bffa1'
$run = 'latency-' + [Guid]::NewGuid().ToString('N').Substring(0,8) + "-$PID"
$out = Join-Path $root ".codex/qa/$run"
$base = Join-Path $root "logs/qa-$run"
[void][IO.Directory]::CreateDirectory($out)
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $base))
function Log([string]$text) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now,$text
    Add-Content -LiteralPath "$base.log" -Encoding UTF8 -Value $line
    Write-Output $line
}
function Read([string]$name) { [IO.File]::ReadAllText((Join-Path $out "observer/$name.cs")) }
function Slice([string]$text,[string]$start,[string]$finish) {
    $first = $text.IndexOf($start,[StringComparison]::Ordinal)
    if ($first -lt 0) { throw "Missing $start" }
    $last = $text.IndexOf($finish,$first,[StringComparison]::Ordinal)
    if ($last -le $first) { throw "Missing $finish" }
    $text.Substring($first,$last-$first)
}
function Unit([string]$name,[string]$text) {
    $path = Join-Path $out "$name.cs"
    [IO.File]::WriteAllText($path,$text)
    $path
}
function Replay([string]$name,[string[]]$files) {
    $files += Join-Path $PSScriptRoot 'Samples.cs'
    $files = @($files | ForEach-Object { [IO.Path]::GetFullPath($_) })
    $deny = 'DllImport|CopyFromScreen|Process\.|AutomationElement|Windows\.Forms|Windows\.Automation|PeekMessage|GetLastInputInfo|Clipboard|NotifyIcon|GetFolderPath|ProtectedData|System\.Net|Registry\.|Microsoft\.Win32\.SystemEvents|Environment\.GetEnvironmentVariable'
    $hit = Select-String -LiteralPath $files -Encoding UTF8 -Pattern $deny | Select-Object -First 1
    if ($hit) { throw "Offline check: $($hit.Filename):$($hit.LineNumber)" }
    Log "isolation=$name checked=$($files.Count)"
    $exe = Join-Path $out "$name.exe"
    $csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $csc /nologo /warnaserror /optimize+ /platform:x64 /codepage:65001 /r:System.Runtime.Serialization.dll "/out:$exe" @files | ForEach-Object { Log $_ }
    if ($LASTEXITCODE) { throw 'compile' }
    $csv = "$base-$name.csv"
    & $exe $csv $count | ForEach-Object { Log $_ }
    if ($LASTEXITCODE) { throw 'sampling' }
    $rows = Import-Csv -LiteralPath $csv
    foreach ($metric in ($rows | Group-Object metric)) {
        if ($metric.Count -ne $count -or ($metric.Group.round | Sort-Object -Unique).Count -ne $count) { throw 'Incomplete samples' }
        $values = @($metric.Group | ForEach-Object { [double]$_.ms } | Sort-Object)
        $p95 = $values[[int][Math]::Ceiling($count * 0.95)-1]
        $bad = @($metric.Group | Where-Object { $_.ok -ne 'True' }).Count
        $limit = [int]$metric.Group[0].limit
        $over = @($values | Where-Object { $limit -gt 0 -and $_ -gt $limit }).Count
        Log "metric=$($metric.Name) n=$count p95_ms=$p95 max_ms=$($values[-1]) threshold=$limit over=$over invalid=$bad"
        if ($bad -or ($limit -gt 0 -and $p95 -gt $limit)) { $script:result = 2 }
    }
    Log "csv=$csv sha256=$((Get-FileHash -LiteralPath $csv).Hash)"
}
try {
    $count = if ($Smoke) { 2 } else { 100 }
    $result = 0
    Log "sha=$sha run=$run part=$Part ps=$($PSVersionTable.PSVersion) count=$count os=$([Environment]::OSVersion.Version) cpu=$([Environment]::ProcessorCount) stopwatch=$([Diagnostics.Stopwatch]::Frequency)"
    Add-Type -AssemblyName Microsoft.VisualBasic
    $machine = New-Object Microsoft.VisualBasic.Devices.ComputerInfo
    Log "ram_bytes=$($machine.TotalPhysicalMemory) available_bytes=$($machine.AvailablePhysicalMemory) clock=wall offline=true release=not_measured"
    $source = @('Timeline','Host','Watch','Windows/Sidebar','Windows/Desktop','Windows/Weixin','App/DesktopHost','App/DesktopGate','App/Ports',
        'Decisions/Contracts','Decisions/DecisionEngine','Decisions/Submission','Decisions/Policy','Decisions/Vault','Decisions/ReviewFlow')
    $paths = @($source | ForEach-Object { "observer/$_.cs" })
    $paths += 'scripts/qa/ReplayDesktop.cs'
    & git -C $root archive --format=zip "--output=$out/code.zip" $sha -- @paths
    if ($LASTEXITCODE) { throw 'archive' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory("$out/code.zip",$out)
    if ($Part -ne 'Desktop') {
        $files = @("$out/observer/Timeline.cs","$out/observer/Watch.cs","$PSScriptRoot/Observation.cs")
        $fixture = [IO.File]::ReadAllText("$out/scripts/qa/ReplayDesktop.cs").Replace('using System.Windows.Forms;', '')
        $fixture = $fixture.Replace((Slice $fixture 'internal class Form' 'internal static class SystemEvents'),'')
        $fixture = $fixture.Replace('sealed partial class Weixin','sealed partial class Weixin : IWindowSource')
        $files += Unit 'Replay' $fixture
        $logic = (Read 'Host').Replace('using System.Windows.Forms;', '').Replace('System.Windows.Forms.Timer','OfflineTimer')
        $files += Unit 'Host' $logic
        $side = Read 'Windows/Sidebar'
        $logic = 'using System; using System.Drawing; using System.Linq; using System.Collections.Generic;' +
            (Slice (Read 'Windows/Weixin') 'internal enum Kind' 'internal interface IUnreadSource') +
            'internal static partial class Desktop {' + (Slice (Read 'Windows/Desktop') 'internal static bool Clear(' 'internal static Rectangle ReadableArea(') + '}' +
            'internal sealed partial class Sidebar {' + (Slice $side 'internal static Rectangle Place(' 'protected override void OnClick(') +
            (Slice $side 'internal void Display(' 'private void Label(') + '}'
        $files += Unit 'Layout' $logic
        Replay 'Observation' $files
    }
    if ($Part -ne 'Observation') { . "$PSScriptRoot/Build-Desktop.ps1" }
    Log "completed exit=$result"
    exit $result
} catch {
    Log "infra_error line=$($_.InvocationInfo.ScriptLineNumber) $($_.Exception.Message)"
    throw
}
