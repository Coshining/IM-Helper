#requires -Version 5.1
[CmdletBinding()]
param([ValidateSet('db5ebb3','358587e','9aba145','4cfe9ad')][string]$Revision = 'db5ebb3')
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
$commit = @{
    'db5ebb3' = 'db5ebb336f7221375ea7441d2416456134072d32'
    '358587e' = '358587ead331de1fd35983b677608f8345e301ea'
    '9aba145' = '9aba1453b807ef02d151aa7f37dfb17491a5a15f'
    '4cfe9ad' = '4cfe9ad0d85c493983fd37eae1fe64dc65c9c733'
}[$Revision]
$titles = $Revision -in @('9aba145','4cfe9ad')
$options = @('/define:IMHELPER_APP')
if ($Revision -eq '4cfe9ad') { $options += '/define:FROZEN_CANDIDATE' }
if ($Revision -ne 'db5ebb3') {
    $options += '/define:CONTINUITY'
}
if ($titles) {
    $options += '/define:TITLE'
}
$run = '{0:yyyyMMdd-HHmmss-fff}-{1}' -f [DateTime]::Now, $PID
$out = Join-Path $root ".codex/qa/$run"
$log = Join-Path $root "logs/qa-host-rounds-$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))
function Report([string]$message) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $message
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}
function Source([string]$name) { [IO.File]::ReadAllText((Join-Path $out "observer/$name.cs")) }
function Slice([string]$text, [string]$first, [string]$last) {
    $start = $text.IndexOf($first, [StringComparison]::Ordinal)
    $end = $text.IndexOf($last, [StringComparison]::Ordinal)
    if ($start -lt 0 -or $end -le $start) { throw "Unmatched boundary: $first" }
    return $text.Substring($start, $end - $start)
}
try {
    Report "revision=$commit ps=$($PSVersionTable.PSVersion) log=qa-host-rounds-$run.log"
    [void][IO.Directory]::CreateDirectory($out)
    $whole = @('Timeline','App/Ports','WeixinAdapter/Evidence','Decisions/Desktop/WritePort',
        'Decisions/Contracts','Decisions/Policy','Decisions/DecisionEngine','Decisions/Vault',
        'Decisions/ReviewFlow','Decisions/Submission')
    if ($Revision -ne 'db5ebb3') {
        $whole += @('Memory/Context','Memory/History','Memory/Identity','Memory/MemoryService','Memory/Messages',
            'Memory/Profile','Memory/Vault','Memory/Desktop/DesktopArchive','Memory/Desktop/MemoryBridge')
    }
    $partial = @('App/DesktopHost','App/ReplyPane','Decisions/Desktop/DesktopAdapter','Decisions/Desktop/DecisionRouter')
    if ($titles) { $partial += 'Memory/Desktop/DesktopAdapter' }
    $paths = @(($whole + $partial) | ForEach-Object { "observer/$_.cs" })
    $zip = Join-Path $out 'source.zip'
    & git -C $root archive --format=zip "--output=$zip" $commit -- @paths
    if ($LASTEXITCODE) { throw 'archive' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $out)
    $files = @($whole | ForEach-Object { Join-Path $out "observer/$_.cs" })
    $code = 'using System; using System.IO; using System.Linq; using System.Threading; using IMHelper.Decisions; namespace IMHelper.App {'
    $code += 'internal sealed partial class DesktopHost {' + (Slice (Source 'App/DesktopHost') 'internal void Poll()' 'private static void StopPart(') + '}'
    $code += 'internal sealed partial class ReplyPane {' + (Slice (Source 'App/ReplyPane') 'internal void Reset(' 'private async void GenerateNow(') + '}'
    $adapter = Source 'Decisions/Desktop/DesktopAdapter'
    $code += (Slice $adapter 'internal sealed partial class DesktopModules' 'private System.Windows.Forms.Timer timer;').Replace('new DecisionRouter(this)', 'new DecisionRouter(this, Trace.Root)')
    $code += Slice $adapter 'public int Pending' 'if (Application.MessageLoop)'
    $code += '}' + (Slice $adapter 'private static Topic Classify(' 'if (timer != null)')
    $code += $adapter.Substring($adapter.LastIndexOf('if (engine != null)', [StringComparison]::Ordinal))
    $code = $code.Replace('bool observed = engine.Observe(data.Target, data.Round);','bool observed = engine.Observe(data.Target, data.Round); Trace.Record(data, observed);')
    $code = $code.Replace('#endif','')
    $code = $code.Replace('private bool submitting;', 'private bool submitting = false;')
    $router = (Source 'Decisions/Desktop/DecisionRouter').Replace('if (turn != null) For(turn.Scope).Incoming', 'Trace.Feed(turn); if (turn != null) For(turn.Scope).Incoming')
    [IO.File]::WriteAllText((Join-Path $out 'HostMethods.cs'), $code)
    [IO.File]::WriteAllText((Join-Path $out 'Router.cs'), $router)
    $files += @('HostMethods.cs','Router.cs') | ForEach-Object { Join-Path $out $_ }
    $files += @('HostFixtures.cs','HostRounds.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
    if ($Revision -ne 'db5ebb3') { $files += Join-Path $PSScriptRoot 'Continuity.cs' }
    if ($titles) {
        $wire = Source 'Memory/Desktop/DesktopAdapter'
        $register = Slice $wire 'partial void RegisterMemory()' 'private void WireMemory('
        $panel = Slice $wire 'Pages.Add(' 'Observed += bridge.Observe;'
        $wire = $wire.Replace($register, '').Replace($panel, '')
        [IO.File]::WriteAllText((Join-Path $out 'WireMemory.cs'), $wire)
        $files += Join-Path $out 'WireMemory.cs'
        $files += Join-Path $PSScriptRoot 'TitleChecks.cs'
        Report 'memory=WireMemory isolated-root title=synthetic-or-absent'
    }
    if (Select-String -LiteralPath $files -Pattern 'DllImport|CopyFromScreen|Process\.(Start\b|GetProcessById)|GetProcessesByName|AutomationElement|System\.Windows\.Forms\.Timer|System\.Windows\.Automation|PeekMessage|GetLastInputInfo|Clipboard\.|NotifyIcon|\.CommitAsync\(' -Quiet) {
        throw 'Unexpected native or write dependency'
    }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe = Join-Path $out 'HostRounds.exe'
    & $compiler /nologo /codepage:65001 /target:exe /platform:x64 /warnaserror @options `
        /r:System.Runtime.Serialization.dll /r:System.Security.dll "/out:$exe" @files | ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'compile' }
    & $exe | ForEach-Object { Report $_ }
    $result = $LASTEXITCODE
    if ($result -notin @(0,2)) { throw 'host replay' }
    Report "completed exit=$result"
    exit $result
} catch {
    Report "infrastructure_error line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    throw
}
