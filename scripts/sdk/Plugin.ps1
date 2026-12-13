#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Build','Test','Seal','Certify','Inspect','Preview','Generate','Desktop','Privacy','Trust')]
    [string]$Action = 'Test',
    [string]$Package = 'sdk/template',
    [ValidateSet('A','B')][string]$Layout = 'A'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$bin = Join-Path $root '.codex/sdk'
$logs = Join-Path $root 'logs'
foreach ($dir in @($logs,$bin)) { [void][IO.Directory]::CreateDirectory($dir) }
$log = Join-Path $logs 'sdk-control.log'
if ((Test-Path $log) -and (Get-Item $log).Length -gt 1MB) { Move-Item -LiteralPath $log -Destination "$log.1" -Force }
function Record([string]$State) {
    Add-Content -LiteralPath $log -Encoding UTF8 -Value ('{0:o} v1 {1} {2}' -f [DateTimeOffset]::Now,$Action,$State)
}
function Compile([string]$OutputFile,[string[]]$SourceFiles,[string[]]$Options) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { '/r:' + (Join-Path $framework "WPF/$_.dll") }
    $refs += @('System.Security','System.Runtime.Serialization','System.IO.Compression','System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
    & "$framework/csc.exe" /nologo /langversion:5 /codepage:65001 /platform:x64 /warnaserror "/out:$bin/$OutputFile" @Options @refs @SourceFiles
    if ($LASTEXITCODE) { throw 'Compilation failed' }
}
function Sources([string[]]$Folders) {
    Get-ChildItem -LiteralPath $Folders -Recurse -File -Filter '*.cs' | ForEach-Object FullName
}
Push-Location $root
try {
    Record 'start'
    if ($Action -eq 'Trust') {
        & "$PSScriptRoot/Bindings.ps1"
        $trustedSources = Sources @('observer','sdk/trust') | Where-Object { $_ -notlike '*\Privacy\Bindings\Decisions.cs' }
        Compile 'Trust.exe' $trustedSources @('/target:exe','/define:SDK_TRUST,IMHELPER_APP','/main:IMHelper.Sdk.SignedChecks')
        & "$bin/Trust.exe"
        if ($LASTEXITCODE) { throw 'Synthetic trust checks failed' }
    } elseif ($Action -eq 'Privacy') {
        $interfaces = @('DesktopRegistration','PrivacyTarget','PrivacyRegistry','IPrivacyCleaner') | ForEach-Object { "observer/Privacy/$_.cs" }
        $sources = $interfaces + @('observer/App/Privacy/Revocation.cs','observer/Privacy/Bindings/Plugins.cs',
            'observer/Extensions/Runtime/PluginGrants.cs','sdk/checks/Privacy.cs')
        Compile 'Privacy.exe' (Sources $sources) @('/target:exe','/define:IMHELPER_APP,SDK_PRIVACY')
        & "$bin/Privacy.exe"
        if ($LASTEXITCODE) { throw 'Synthetic privacy checks failed' }
    } elseif ($Action -eq 'Desktop') {
        Compile 'Integration.exe' (Sources observer) @('/target:winexe','/define:IMHELPER_APP')
    } else {
        & "$PSScriptRoot/Bindings.ps1" -Generate:($Action -eq 'Generate')
        if ($Action -ne 'Generate') {
            Compile 'Probe.exe' (Sources @('observer/Extensions/Wire','sdk/process')) @('/target:exe')
            Compile 'Check.exe' (Sources @('observer/Extensions','sdk/checks')) @('/target:exe')
            if ($Action -ne 'Build') {
                & "$bin/Check.exe" $Action $Package $Layout
                if ($LASTEXITCODE) { throw 'SDK check failed' }
            }
        }
    }
    Record 'ok'
} catch {
    Record "failed line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
} finally { Pop-Location }
