#requires -Version 5.1
[CmdletBinding()]
param([switch]$CheckHost)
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
    $modules = @('Moments','Replies') | ForEach-Object { Join-Path $root "observer/$_" }
    $files = @(Get-ChildItem -LiteralPath ($modules + @($PSScriptRoot)) -Recurse -File -Filter '*.cs' | ForEach-Object FullName)
    $files += @('App/DesktopGate','App/Ports','App/ConsoleWindow','Timeline','Windows/Desktop','Windows/Weixin','Observation/WindowLifetime','Audit') | ForEach-Object { Join-Path $root "observer/$_.cs" }
    $files += @('Diagnostics/LogRetention','Diagnostics/RetentionPolicy') | ForEach-Object { Join-Path $root "observer/$_.cs" }
    $files += Join-Path $root 'observer/App/Privacy/Revocation.cs'
    $files += @('DesktopRegistration','IPrivacyCleaner','PrivacyRegistry','PrivacyTarget','Bindings/Moments') | ForEach-Object { Join-Path $root "observer/Privacy/$_.cs" }
    $exe = Join-Path $bin 'Checks.exe'
    & "$framework/csc.exe" /nologo /define:IMHELPER_APP /langversion:5 /codepage:65001 /warnaserror /platform:x64 /r:System.Net.Http.dll /r:System.Security.dll /r:System.Runtime.Serialization.dll "/out:$exe" @refs @files
    if ($LASTEXITCODE) { throw 'Build failed' }
    $sandbox = Join-Path $bin ([Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory((Join-Path $sandbox 'logs'))
    Push-Location $sandbox
    try { $result = & $exe (Join-Path $sandbox 'data') } finally { Pop-Location }
    if ($LASTEXITCODE) { throw ($result -join "`n") }
    Write-State ('pass checks=' + [int]$result)
    if ($CheckHost) {
        $refs += @('System.Security','System.Runtime.Serialization','System.IO.Compression',
            'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
        $sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'observer') -Filter '*.cs' -Recurse -File | ForEach-Object FullName)
        $hostExe = Join-Path $bin 'HostBuild.exe'
        $response = Join-Path $bin 'host.rsp'
        [IO.File]::WriteAllLines($response, [string[]]@($sources | ForEach-Object { '"' + $_ + '"' }), [Text.Encoding]::UTF8)
        & "$framework/csc.exe" /nologo /define:IMHELPER_APP /langversion:5 /codepage:65001 /target:winexe /platform:x64 /warnaserror "/out:$hostExe" @refs "@$response"
        if ($LASTEXITCODE) { throw 'Host build failed' }
        Write-State 'host built only'
    }
} catch {
    Write-State 'failed'
    throw
}
