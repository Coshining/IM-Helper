#requires -Version 5.1
[CmdletBinding()]
param([switch]$SyntheticWindow)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
try {
    [void][IO.Directory]::CreateDirectory((Join-Path $root 'logs'))
    $log = Join-Path $root 'logs/weixin-device.log'
    function Trace([string]$message) {
        Add-Content -LiteralPath $log -Encoding UTF8 -Value ('{0:o} {1}' -f [DateTimeOffset]::Now, $message)
        Write-Output $message
    }
    Trace "synthetic start ps=$($PSVersionTable.PSVersion) window=$($SyntheticWindow.IsPresent)"
    $bin = Join-Path $root ('.codex/weixin-device/' + [Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($bin)
    $exe = Join-Path $bin 'Checks.exe'
    $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { '/r:' + (Join-Path $fx "WPF/$_.dll") }
    $sources = @('observer/App/Ports.cs','observer/App/DesktopGate.cs','observer/Decisions/Desktop/WritePort.cs',
        'observer/Timeline.cs','observer/Audit.cs','observer/Diagnostics/LogRetention.cs','observer/Diagnostics/RetentionPolicy.cs',
        'observer/Windows/Weixin.cs','observer/Windows/Desktop.cs',
        'observer/Windows/Recognizer.cs','observer/App/AssistantTarget.cs','observer/Replies/ReplyContext.cs','observer/Replies/ReplyPreview.cs',
        'observer/Replies/ReplyStore.cs','observer/Replies/CloudReplyService.cs','observer/Replies/ReplyResult.cs',
        'observer/App/Privacy/Revocation.cs','observer/Privacy/DesktopRegistration.cs','observer/Privacy/Bindings/Weixin.cs',
        'observer/Privacy/IPrivacyCleaner.cs','observer/Privacy/PrivacyTarget.cs','observer/Privacy/PrivacyRegistry.cs')
    $sources = $sources | ForEach-Object { (Resolve-Path -LiteralPath $_).Path }
    $sources += Get-ChildItem -Path 'observer/Decisions','observer/Observation','observer/WeixinAdapter','observer/WeixinAdapter/Root','observer/WeixinAdapter/Daily','scripts/weixin','scripts/weixin/privacy','scripts/weixin/daily' -File -Filter '*.cs' | ForEach-Object FullName
    & "$fx/csc.exe" /nologo /define:IMHELPER_APP /codepage:65001 /langversion:5 /platform:x64 /warnaserror /r:System.Net.Http.dll /r:System.Security.dll /r:System.Runtime.Serialization.dll "/out:$exe" @refs @sources
    if ($LASTEXITCODE) { throw 'device compile failed' }
    $options = @()
    if ($SyntheticWindow) { $options += '--synthetic-window' }
    Push-Location $bin
    try {
        & $exe @options | ForEach-Object { Trace $_ }
        if ($LASTEXITCODE) { throw 'synthetic checks failed' }
    } finally { Pop-Location }
    Trace 'synthetic pass'
} catch {
    Trace "failed line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
} finally { Pop-Location }
