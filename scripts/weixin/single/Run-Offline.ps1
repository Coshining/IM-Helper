#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
Push-Location $root
try {
    [void][IO.Directory]::CreateDirectory((Join-Path $root 'logs'))
    $log = Join-Path $root 'logs/weixin-single-offline.log'

    function Trace([string]$message) {
        $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $message
        Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
        Write-Output $line
    }

    Trace 'single-test synthetic start'

    $bin = Join-Path $root '.codex/weixin-single'
    [void][IO.Directory]::CreateDirectory($bin)
    $exe = Join-Path $bin 'SingleChecks.exe'
    $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    if (-not (Test-Path -LiteralPath (Join-Path $fx 'csc.exe'))) {
        throw 'csc.exe not found'
    }

    $wpf = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object {
        '/r:' + (Join-Path $fx "WPF/$_.dll")
    }
    $desktop = @('System.Windows.Forms','System.Drawing') | ForEach-Object {
        '/r:' + (Join-Path $fx "$_.dll")
    }
    $refs = @($wpf + $desktop)

    $sources = @(
        'observer/App/Ports.cs',
        'observer/App/DesktopGate.cs',
        'observer/Decisions/Desktop/WritePort.cs',
        'observer/Timeline.cs',
        'observer/Audit.cs',
        'observer/Diagnostics/LogRetention.cs',
        'observer/Diagnostics/RetentionPolicy.cs',
        'observer/Windows/Weixin.cs',
        'observer/Windows/Desktop.cs',
        'observer/Observation/WindowLifetime.cs',
        'observer/Replies/ReplyContext.cs',
        'observer/Replies/ReplyPreview.cs',
        'observer/Replies/ReplyStore.cs',
        'observer/Replies/CloudReplyService.cs',
        'observer/Replies/ReplyResult.cs',
        'observer/Decisions/Contracts.cs',
        'observer/Decisions/Policy.cs',
        'observer/Decisions/Vault.cs'
    ) | ForEach-Object { (Resolve-Path -LiteralPath $_).Path }

    $sources += Get-ChildItem -Path 'observer/WeixinAdapter' -File -Recurse -Filter '*.cs' |
        ForEach-Object FullName
    $sources += Get-ChildItem -Path 'scripts/weixin/single' -File -Filter '*.cs' |
        ForEach-Object FullName

    & (Join-Path $fx 'csc.exe') /nologo /define:IMHELPER_APP /codepage:65001 /langversion:5 `
        /platform:x64 /warnaserror /r:System.Net.Http.dll /r:System.Security.dll `
        /r:System.Runtime.Serialization.dll "/out:$exe" @refs @sources
    if ($LASTEXITCODE) { throw 'single-test compile failed' }

    & $exe | ForEach-Object { Trace $_ }
    if ($LASTEXITCODE) { throw 'synthetic single-test checks failed' }

    Trace 'single-test synthetic pass'
}
catch {
    Trace "failed line=$($_.InvocationInfo.ScriptLineNumber) message=$($_.Exception.Message)"
    throw
}
finally {
    Pop-Location
}
