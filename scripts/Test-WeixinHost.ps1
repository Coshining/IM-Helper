#requires -Version 5.1
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$logDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'logs'
[void][System.IO.Directory]::CreateDirectory($logDir)
$logFile = Join-Path $logDir 'weixin-host.log'

function Write-HostCheck([string]$Message) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $Message
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
    Write-Output $line
}

try {
    $sessionId = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
    $clients = @(Get-Process -Name 'Weixin','WeChat' -ErrorAction SilentlyContinue |
        Where-Object { $_.SessionId -eq $sessionId })
    $hosts = @($clients | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero })
    $versions = @($clients | ForEach-Object {
        $version = $_.MainModule.FileVersionInfo.FileVersion
        if ($version -match '^\d+(\.\d+){1,3}$') { $version } else { 'unknown' }
    } | Sort-Object -Unique)
    Write-HostCheck ('powershell={0} processes={1} hostsWithMainWindow={2} versions={3}' -f
        $PSVersionTable.PSVersion, $clients.Count, $hosts.Count, ($versions -join ','))
} catch {
    Write-HostCheck ('checkFailed={0}' -f $_.Exception.GetType().Name)
    throw
}
