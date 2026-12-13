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
function Assert-Offline([string[]]$sources) {
    $forbidden = 'DllImport|CopyFromScreen|Process\.(Start\b|GetProcessById)|GetProcessesByName|AutomationElement|System\.Windows\.Forms\.Timer|System\.Windows\.Automation|PeekMessage|GetLastInputInfo'
    foreach ($file in $sources) {
        $hit = Select-String -LiteralPath $file -Encoding UTF8 -Pattern $forbidden | Select-Object -First 1
        if ($hit) {
            Report "blocked=$($hit.Filename):$($hit.LineNumber) dependency=$($hit.Matches[0].Value)"
            throw 'Unexpected native dependency'
        }
    }
    Report "offline_checked=$($sources.Count)"
}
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
    $app = @('observer/Timeline.cs','observer/Windows/Sidebar.cs','observer/Host.cs',
        'observer/Watch.cs','observer/Windows/Desktop.cs','observer/Windows/Weixin.cs')
    $lifetime = 'observer/Observation/WindowLifetime.cs'
    if (& git -C $root ls-tree --name-only $commit -- $lifetime) { $app += $lifetime }
    Export-Commit $commit $app

    $parts = @('observer/Timeline.cs','observer/Windows/Sidebar.cs','scripts/qa/ReadOnlyChecks.cs',
        'scripts/qa/WindowChecks.cs','scripts/qa/ReplayDesktop.cs')
    foreach ($name in @('Host.cs','Watch.cs')) {
        $text = (Source "observer/$name").Replace('DateTime.UtcNow','ReplayClock.UtcNow')
        $text = $text.Replace('System.Windows.Forms.Timer','OfflineTimer')
        [IO.File]::WriteAllText((Join-Path $out $name), $text)
        $parts += $name
    }
    $window = Section (Source 'observer/Windows/Weixin.cs') 'internal enum Kind' 'public List<Target> Discover()'
    $dispatch = $window.Contains('Target Resolve()')
    if ($dispatch) {
        $discover = Section (Source 'observer/Windows/Weixin.cs') 'public List<Target> Discover()' 'var clients = '
        $inspect = Section (Source 'observer/Windows/Weixin.cs') 'private static void Inspect(' 'internal static void Report()'
        $inspect = $inspect.Replace('AutomationElement.FromHandle(handle).Current.ClassName','Dispatch.Role(handle)')
        if ($inspect.Contains('private static bool HasControl(')) {
            $inspect = Section $inspect 'private static void Inspect(' 'private static bool HasControl('
            $inspect = $inspect.Replace('var root = AutomationElement.FromHandle(handle);','var root = Dispatch.Controls(handle);')
            $inspect = $inspect.Replace('var role = root.Current.ClassName;', 'var role = Dispatch.Role(handle);')
            $inspect = $inspect.Replace('HasControl(root, ControlType.Edit, AutomationElement.AutomationIdProperty, "chat_input_field")','root.Input')
            $inspect = $inspect -replace 'HasControl\(root, ControlType\.List, AutomationElement\.NameProperty, "\u6d88\u606f"\)', 'root.Messages'
            Report 'qt-controls=synthetic'
        }
        $inspect = $inspect.Replace('ElementNotAvailableException','InvalidOperationException')
        $window += $discover + 'return AllWindows(); }' + $inspect
    }
    $clear = Section (Source 'observer/Windows/Desktop.cs') 'internal static bool Clear(' 'internal static Rectangle ReadableArea('
    $safe = "using System; using System.Collections.Generic; using System.Drawing; using System.Linq;`n" +
        $window.Replace('sealed class Weixin','sealed partial class Weixin') + "}`ninternal static partial class Desktop {`n$clear}"
    [IO.File]::WriteAllText((Join-Path $out 'WindowLogic.cs'), $safe)
    $parts += 'WindowLogic.cs'
    $options = @()
    if ($app -contains $lifetime) {
        $options += '/define:LIFETIME'
        $native = Source $lifetime
        $imports = Section $native '[DllImport(' 'private readonly Target target;'
        $native = $native.Replace($imports, '').Replace('sealed class WindowLifetime','sealed partial class WindowLifetime')
        $native = $native.Replace('Process.GetProcessById(pid)', 'SyntheticProcess.From(pid)')
        [IO.File]::WriteAllText((Join-Path $out 'Lifetime.cs'), $native)
        $parts += 'Lifetime.cs'
        $fixture = (Source 'scripts/qa/ReplayDesktop.cs').Replace('pid, kind, caption);','pid, kind, caption, pid + 1000, pid + 10);')
        $fixture = $fixture.Replace('private static void GetWindowThreadProcessId','internal static int GetWindowThreadProcessId')
        $fixture = $fixture.Replace('pid = Find(handle).Target.Pid;','pid = Find(handle).Target.Pid; return Find(handle).Target.ThreadId;')
        $fixture = $fixture.Replace('return Desktop.Layers.Select','WindowLifetime.Deliver(); return Desktop.Layers.Select')
        if ($dispatch) {
            $options += '/define:DISPATCH'
            $fixture = $fixture.Replace('public List<Target> Discover() { WindowLifetime.', 'private List<Target> AllWindows() { WindowLifetime.')
            $fixture = $fixture.Replace('private static string Caption(IntPtr handle)', 'internal static string Caption(IntPtr handle)')
            Report 'targeted-discovery=source poll=synthetic role=synthetic'
        }
        [IO.File]::WriteAllText((Join-Path $out 'scripts/qa/ReplayDesktop.cs'), $fixture)
        Report 'lifetime=synthetic-dispatch-before-discovery process=synthetic'
    }
    $files = @($parts | ForEach-Object { Join-Path $out $_ })
    $files += Join-Path $PSScriptRoot 'OfflineTimer.cs'
    if ($dispatch) { $files += Join-Path $PSScriptRoot 'dispatch/Dispatch.cs' }
    Assert-Offline $files
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe = Join-Path $out 'Regression.exe'
    & $compiler /nologo /codepage:65001 /target:exe /platform:x64 /warnaserror "/out:$exe" @options @files |
        ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'compile' }
    $lines = @(& $exe)
    $result = $LASTEXITCODE
    $lines | ForEach-Object { Report $_ }
    $cases = @($lines | Where-Object { $_ -match '^(PASS|FAIL) T(01|02|08)\.' } | ForEach-Object { ($_ -split ' ')[1] })
    if ($result -notin @(0,2) -or $cases.Count -ne 45 -or @($cases | Sort-Object -Unique).Count -ne 45) {
        throw 'Incomplete original suite'
    }
    Report "original=45 exit=$result"
    if ((Source 'Watch.cs') -match 'bool Revalidate\(') {
        $fixture = (Source 'scripts/qa/ReplayDesktop.cs').Replace('window.Reads++;','window.Reads++; ActionChecks.OnCapture();')
        [IO.File]::WriteAllText((Join-Path $out 'ActionDesktop.cs'), $fixture)
        $extra = @($files | Where-Object { (Split-Path -Leaf $_) -ne 'ReplayDesktop.cs' })
        $extra += Join-Path $out 'ActionDesktop.cs'
        $extra += Join-Path $PSScriptRoot 'ActionChecks.cs'
        if ((Source 'Watch.cs').Contains('interface IObservationBinding')) {
            $options += '/define:BINDING'
            $extra += Join-Path $PSScriptRoot 'dispatch/BindingChecks.cs'
            Report 'binding=synthetic-surface-generation-snapshot'
            if ((Source 'Watch.cs').Contains('private bool ConfirmBinding(')) {
                $options += '/define:CONFIRM'
                $extra += Join-Path $PSScriptRoot 'dispatch/ConfirmChecks.cs'
            }
        }
        if (($app -contains $lifetime) -and (Source 'Host.cs') -match 'edge\.Fold\(') {
            $options += '/define:EDGE'
            $extra += Join-Path $PSScriptRoot 'HostChecks.cs'
            if ($dispatch) { $extra += Join-Path $PSScriptRoot 'dispatch/DispatchChecks.cs' }
            if ($dispatch -and $window.Contains('root.Messages') -and (Source 'Watch.cs').Contains('private bool CheckFrame(')) {
                $options += '/define:DOUBLE_CHECK'
                $extra += Join-Path $PSScriptRoot 'dispatch/FocusChecks.cs'
            }
        }
        $actions = Join-Path $out 'Actions.exe'
        Assert-Offline $extra
        & $compiler /nologo /codepage:65001 /target:exe /platform:x64 /warnaserror /main:ActionChecks "/out:$actions" @options @extra |
            ForEach-Object { Report $_ }
        if ($LASTEXITCODE) { throw 'action compile' }
        & $actions | ForEach-Object { Report $_ }
        $actionResult = $LASTEXITCODE
        if ($actionResult -notin @(0,2)) { throw 'action replay' }
        if ($actionResult -eq 2) { $result = 2 }
    } else {
        & git -C $root merge-base --is-ancestor df9d872 $commit
        if ($LASTEXITCODE -ne 1) { throw 'Missing Revalidate' }
        Report 'actions=unavailable before=df9d872'
    }
    Report "completed exit=$result"
    exit $result
} catch {
    Report "infrastructure_error line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    throw
}
