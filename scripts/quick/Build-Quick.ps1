#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(ParameterSetName='Launch')][switch]$Launch,
    [Parameter(ParameterSetName='Local')][switch]$CheckLocal,
    [Parameter(ParameterSetName='Build')][switch]$Smoke
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$scripts = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $scripts
$logs = [IO.Directory]::CreateDirectory((Join-Path $root 'logs'))
function Report([string]$state) {
    Add-Content -LiteralPath (Join-Path $logs.FullName 'quick-build.log') -Encoding UTF8 -Value ('{0:o} {1}' -f [DateTimeOffset]::Now,$state)
}
$main = 'D:\project\IM-Helper'
$relative = '.codex/IM-Helper/IM-Helper-v2.exe'
$exe = Join-Path $main $relative
$folder = Split-Path -Parent $exe
if ($Launch) {
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Build v2 first' }
    Start-Process -FilePath $exe -WorkingDirectory $folder -WindowStyle Normal
    return
}
Report 'build-start'
try {
    & git -C $main check-ignore -q -- $relative
    if ($LASTEXITCODE) { throw 'Output is not ignored' }
    $bin = [IO.Directory]::CreateDirectory((Join-Path $root '.codex/quick')).FullName
    $candidate = Join-Path $bin ('IM-Helper-v2-' + [Guid]::NewGuid().ToString('N') + '.exe')
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $sources = @('Program.cs','Sidebar.cs','Actions.cs','Templates.cs','ContactNotes.cs') |
        ForEach-Object { Join-Path $PSScriptRoot $_ }
    $ai = Join-Path $scripts 'quick-ai/QuickAi.cs'
    $attach = Join-Path $scripts 'quick-attach/QuickAttach.cs'
    $intake = Join-Path $scripts 'quick-attach/QuickIntake.cs'
    $read = Join-Path $scripts 'quick-ai/QuickRead.cs'
    $features = @()
    $options = @('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Net.Http.dll','/r:System.Runtime.Serialization.dll')
    if (!$CheckLocal) {
        foreach ($module in $ai,$attach,$intake,$read) {
            if (!(Test-Path -LiteralPath $module -PathType Leaf)) {
                throw ('Missing module: ' + [IO.Path]::GetFileName($module))
            }
            $sources += $module
        }
        $features = @('QUICK_AI','QUICK_ATTACH','QUICK_INTAKE','QUICK_READ')
        $vision = Join-Path $scripts 'quick-vision'
        if ((Test-Path -LiteralPath (Join-Path $vision 'QuickVision.cs') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $vision 'QuickVisionReader.cs') -PathType Leaf)) {
            $uv = (Get-Command uv.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
            $paths = [IO.Path]::ChangeExtension($candidate, 'QuickPaths.cs')
            $constants = @(
                'internal static class QuickPaths {'
                ('    internal const string Root = @"' + [IO.Path]::GetFullPath($root).Replace('"','""') + '";')
                ('    internal const string Uv = @"' + $uv.Replace('"','""') + '";')
                '}'
            )
            [IO.File]::WriteAllLines($paths, [string[]]$constants, [Text.Encoding]::UTF8)
            $sources += $paths
            $sources += @(Get-ChildItem -LiteralPath $vision -File -Filter '*.cs' | ForEach-Object FullName)
            $features += 'QUICK_VISION'
        }
        $wpf = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/WPF'
        foreach ($ref in 'UIAutomationClient','UIAutomationTypes','WindowsBase') {
            $options += "/r:$wpf/$ref.dll"
        }
    }
    if ($features.Count) { $options += '/define:' + ($features -join ',') }
    & $compiler /nologo /platform:x64 /target:winexe /langversion:5 /codepage:65001 /warnaserror /optimize+ "/out:$candidate" @options @sources
    if ($LASTEXITCODE) { throw 'Compile failed' }
    if ($CheckLocal) {
        Report 'local-compile-pass'
        Write-Output 'Local compile passed; not published'
        return
    }
    if ($Smoke) {
        $check = Start-Process -FilePath $candidate -WorkingDirectory $bin -ArgumentList '--smoke' -WindowStyle Hidden -PassThru -Wait
        if ($check.ExitCode -ne 0) { throw 'Offline smoke failed' }
    }
    [void][IO.Directory]::CreateDirectory($folder)
    $staged = Join-Path $folder ([IO.Path]::GetFileName($candidate) + '.tmp')
    [IO.File]::Copy($candidate, $staged, $false)
    if ([IO.File]::Exists($exe)) { [IO.File]::Replace($staged, $exe, [NullString]::Value) }
    else { [IO.File]::Move($staged, $exe) }
    Report 'build-pass'
    Write-Output "Ready: $exe; modules: local $($features -join ' ')"
} catch {
    Report 'build-failed'
    throw
}
