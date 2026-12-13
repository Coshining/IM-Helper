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
if ($Launch) {
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Build first' }
    Start-Process -FilePath $exe -WorkingDirectory $folder -WindowStyle Normal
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
    $options = @('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Net.Http.dll','/r:System.Runtime.Serialization.dll')
    if (Test-Path -LiteralPath $ai -PathType Leaf) {
        $sources += $ai
        $options += '/define:QUICK_AI'
    }
    & $compiler /nologo /platform:x64 /target:winexe /langversion:5 /codepage:65001 /warnaserror /optimize+ "/out:$candidate" @options @sources
    if ($LASTEXITCODE) { throw 'Compile failed' }
    $check = Start-Process -FilePath $candidate -WorkingDirectory $bin -ArgumentList '--smoke' -WindowStyle Hidden -PassThru -Wait
    if ($check.ExitCode -ne 0) { throw 'Offline smoke failed' }
    [void][IO.Directory]::CreateDirectory($folder)
    Copy-Item -LiteralPath $candidate -Destination $exe -Force
    Report 'build-smoke-pass'
    Write-Output "Ready: $exe; QUICK_AI=$($options -contains '/define:QUICK_AI')"
} catch {
    Report 'build-failed'
    throw
}
