#requires -Version 5.1
[CmdletBinding()]
param([ValidateRange(1000,100000)][int]$Rounds = 1200)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$logs = Join-Path $root 'logs'
$out = Join-Path $root ('.codex/decisions/' + [Guid]::NewGuid().ToString('N'))
foreach ($dir in @($logs,$out)) { [void][IO.Directory]::CreateDirectory($dir) }
$log = Join-Path $logs ('decisions-{0:yyyyMMdd}.log' -f [DateTime]::UtcNow)
$timer = [Diagnostics.Stopwatch]::StartNew()
$result = 'failed'
try {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $src = @(Get-ChildItem -LiteralPath (Join-Path $root 'observer/Decisions') -Recurse -File -Filter '*.cs' | ForEach-Object FullName)
    $options = @('/nologo','/codepage:65001','/langversion:5','/target:library','/warnaserror','/platform:x64')
    $dll = Join-Path $out 'Decisions.dll'
    & $csc @options "/out:$dll" @src
    if ($LASTEXITCODE) { throw 'Library build failed' }
    $checks = Join-Path $out 'DecisionChecks.dll'
    $ports = Join-Path $root 'observer/App/Ports.cs'
    $timeline = Join-Path $root 'observer/Timeline.cs'
    $gate = Join-Path $root 'observer/App/DesktopGate.cs'
    $replies = @(Get-ChildItem -LiteralPath (Join-Path $root 'observer/Replies') -File -Filter 'Reply*.cs' | ForEach-Object FullName)
    $replies += Join-Path $root 'observer/Replies/CloudReplyService.cs'
    $replies += Join-Path $root 'observer/Replies/Managed/IManagedReplies.cs'
    $privacy = @('PrivacyTarget','IPrivacyCleaner','PrivacyRegistry','DesktopRegistration','Bindings/Decisions') |
        ForEach-Object { Join-Path $root ("observer/Privacy/$_.cs") }
    $privacy += Join-Path $root 'observer/App/Privacy/Revocation.cs'
    & $csc @options '/define:DECISION_CHECKS,IMHELPER_APP,DECISION_PRIVACY_CHECKS' '/r:System.Net.Http.dll' "/out:$checks" @src $ports $timeline $gate @replies @privacy
    if ($LASTEXITCODE) { throw 'Check build failed' }
    $suite = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($checks)).GetType('IMHelper.Decisions.Checks.Suite', $true)
    $stats = $suite::Run($out, $Rounds)
    if ($stats -notmatch '^([a-z]+=[0-9]+ )*[a-z]+=[0-9]+\z') { throw 'Invalid statistics' }
    $result = "passed $stats"
} finally {
    $line = '{0:o} requested={1} ms={2} {3}' -f [DateTime]::UtcNow,$Rounds,$timer.ElapsedMilliseconds,$result
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}
