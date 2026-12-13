#requires -Version 5.1
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$suite = Join-Path $root '.codex/diagnostics-tests'
$run = Join-Path $suite ('{0:yyyyMMdd-HHmmss}-{1}' -f [DateTime]::UtcNow, [Guid]::NewGuid().ToString('N').Substring(0, 10))
$bin = Join-Path $run 'bin'
$case = Join-Path $run 'case'
foreach ($dir in @($bin, $case)) { [void][IO.Directory]::CreateDirectory($dir) }
$control = Join-Path $run 'control.log'

function Write-Run([string]$message) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $message
    Add-Content -LiteralPath $control -Value $line -Encoding UTF8
    Write-Output $line
}

try {
    Write-Run "start ps=$($PSVersionTable.PSVersion)"
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe = Join-Path $bin 'DiagnosticsChecks.exe'
    $files = @((Join-Path $PSScriptRoot 'DiagnosticsChecks.cs'))
    $files += @(Get-ChildItem -LiteralPath (Join-Path $root 'observer/Diagnostics') -Filter '*.cs' -File | ForEach-Object FullName)
    $files += (Join-Path $root 'observer/Audit.cs')
    & $compiler /nologo /codepage:65001 /langversion:5 /platform:x64 /warnaserror '/r:System.IO.Compression.dll' "/out:$exe" @files
    if ($LASTEXITCODE) { throw 'Diagnostics compile failed' }

    $output = @(& $exe $case)
    $code = $LASTEXITCODE
    $text = $output -join [Environment]::NewLine
    Write-Run $text
    if ($code -ne 0 -or $text -notmatch 'INFO completed') { throw "Diagnostics checks failed code=$code" }
    Write-Run 'pass'
} catch {
    Write-Run "failed line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    throw
}
