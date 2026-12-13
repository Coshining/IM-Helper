#requires -Version 5.1
param([Parameter(Mandatory=$true)][ValidatePattern('^[a-f0-9]{12,32}$')][string]$RunId)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$log = Join-Path $root ('logs/learning-check-{0:yyyyMMdd}.log' -f (Get-Date))
$expected = Join-Path $root ".codex/learning/$RunId/LearningChecks.exe"
"$(Get-Date -Format o) $RunId stop offline check" | Add-Content $log
Get-Process -Name LearningChecks -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $expected } | Stop-Process
