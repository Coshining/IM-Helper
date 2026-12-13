#requires -Version 5.1
[CmdletBinding()]
param([switch]$Launch)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$scripts = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $scripts
$logs = [IO.Directory]::CreateDirectory((Join-Path $root 'logs'))
function Report([string]$state) {
    Add-Content -LiteralPath (Join-Path $logs.FullName 'quick-build.log') -Encoding UTF8 -Value ('{0:o} {1}' -f [DateTimeOffset]::Now,$state)
}
$main = 'D:\project\IM-Helper'
$relative = '.codex/IM-Helper/IM-Helper.exe'
$exe = Join-Path $main $relative
$folder = Split-Path -Parent $exe
$alternate = Join-Path $folder 'IM-Helper-Next.exe'
if ($Launch) {
    $latest = Get-Item -LiteralPath $exe,$alternate -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (!$latest) { throw 'Build first' }
    Start-Process -FilePath $latest.FullName -WorkingDirectory $folder -WindowStyle Normal
    return
}
Report 'build-start'
try {
    & git -C $main check-ignore -q -- $relative
    if ($LASTEXITCODE) { throw 'Output is not ignored' }
    $bin = [IO.Directory]::CreateDirectory((Join-Path $root '.codex/quick')).FullName
    $candidate = Join-Path $bin 'IM-Helper.exe'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | ForEach-Object FullName)
    $ai = Join-Path $scripts 'quick-ai/QuickAi.cs'
    $attach = Join-Path $scripts 'quick-attach/QuickAttach.cs'
    $read = Join-Path $scripts 'quick-ai/QuickRead.cs'
    $features = @()
    $options = @('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Net.Http.dll','/r:System.Runtime.Serialization.dll')
    if (Test-Path -LiteralPath $ai -PathType Leaf) {
        $sources += $ai
        $features += 'QUICK_AI'
    }
    if (Test-Path -LiteralPath $attach -PathType Leaf) {
        $sources += $attach
        $features += 'QUICK_ATTACH'
        if ((Test-Path -LiteralPath $read -PathType Leaf) -and
            ((Get-Content -LiteralPath $attach -Raw -Encoding UTF8) -cmatch '\bstatic\s+(?:readonly\s+)?[\w.<>?]+\s+Selected\b')) {
            $sources += $read
            $features += 'QUICK_READ'
            $wpf = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/WPF'
            foreach ($ref in 'UIAutomationClient','UIAutomationTypes','WindowsBase') {
                $options += "/r:$wpf/$ref.dll"
            }
        }
    }
    if ($features.Count) { $options += '/define:' + ($features -join ',') }
    & $compiler /nologo /platform:x64 /target:winexe /langversion:5 /codepage:65001 /warnaserror /optimize+ "/out:$candidate" @options @sources
    if ($LASTEXITCODE) { throw 'Compile failed' }
    $check = Start-Process -FilePath $candidate -WorkingDirectory $bin -ArgumentList '--smoke' -WindowStyle Hidden -PassThru -Wait
    if ($check.ExitCode -ne 0) { throw 'Offline smoke failed' }
    [void][IO.Directory]::CreateDirectory($folder)
    try { [IO.File]::Copy($candidate, $exe, $true) }
    catch [IO.IOException] {
        if (($_.Exception.HResult -band 65535) -notin 32,33,1224) { throw }
        & git -C $main check-ignore -q -- $alternate
        if ($LASTEXITCODE) { throw 'Alternate output is not ignored' }
        $exe = $alternate
        [IO.File]::Copy($candidate, $exe, $true)
    }
    Report 'build-smoke-pass'
    Write-Output "Ready: $exe; modules: local $($features -join ' ')"
} catch {
    Report 'build-failed'
    throw
}
