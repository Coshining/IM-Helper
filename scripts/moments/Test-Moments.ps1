#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$logs = Join-Path $root 'logs'
$bin = Join-Path $root '.codex/moments-checks'
foreach ($dir in @($logs,$bin)) { [void][IO.Directory]::CreateDirectory($dir) }
$log = Join-Path $logs 'moments-checks.log'
$watch = [Diagnostics.Stopwatch]::StartNew()
function Write-State([string]$state) {
    $line = '{0:o} moments v1 {1} ms={2}' -f [DateTimeOffset]::Now,$state,$watch.ElapsedMilliseconds
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}
Write-State 'start synthetic'
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object {
        '/r:' + (Join-Path $framework "WPF/$_.dll")
    }
    $files = @(Get-ChildItem -LiteralPath (Join-Path $root 'observer/Moments'),$PSScriptRoot -Recurse -File -Filter '*.cs' | ForEach-Object FullName)
    $files += @('App/DesktopGate','Windows/Desktop','Windows/Weixin','Observation/WindowLifetime','Audit') | ForEach-Object { Join-Path $root "observer/$_.cs" }
    $exe = Join-Path $bin 'Checks.exe'
    & "$framework/csc.exe" /nologo /langversion:5 /codepage:65001 /warnaserror /platform:x64 /r:System.Security.dll /r:System.Runtime.Serialization.dll "/out:$exe" @refs @files
    if ($LASTEXITCODE) { throw 'Build failed' }
    $result = & $exe (Join-Path $bin ([Guid]::NewGuid().ToString('N')))
    if ($LASTEXITCODE) { throw ($result -join "`n") }
    Write-State ('pass checks=' + [int]$result)
} catch {
    Write-State 'failed'
    throw
}
