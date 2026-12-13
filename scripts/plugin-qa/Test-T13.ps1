[CmdletBinding()]
param(
    [switch]$Seal
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$package = "plugins/qa-second"
$logPath = Join-Path $repoRoot "logs/t13-second.log"
$sdkScript = Join-Path $repoRoot "scripts/sdk/Plugin.ps1"

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $logPath) | Out-Null
function Write-Status([string]$Message) {
    "$(Get-Date -Format o) $Message" | Add-Content -Encoding UTF8 -LiteralPath $logPath
}

function Invoke-SdkAction([string]$Action) {
    $arguments = @('-Action', $Action, '-Package', $package)
    if ($Action -ne 'Seal') { $arguments += @('-Layout', 'B') }
    Write-Status "$Action start"
    $output = & powershell.exe -NoProfile -File $sdkScript @arguments
    $code = $LASTEXITCODE
    Write-Output $output
    Write-Status "$Action exit=$code"
    if ($code -ne 0) { throw "$Action failed: $code" }
    if ($Action -eq 'Certify' -and -not ($output -match '虚拟 IM B 认证通过')) {
        throw 'Missing Virtual IM B certification result'
    }
}

Write-Status 'T13 start'
Push-Location $repoRoot
try {
    if ($Seal) { Invoke-SdkAction 'Seal' }
    Invoke-SdkAction 'Preview'
    Invoke-SdkAction 'Certify'
    Write-Status 'T13 passed'
}
catch {
    Write-Status 'T13 failed'
    throw
}
finally {
    Pop-Location
}
