#requires -Version 5.1
[CmdletBinding()]
param([switch]$BuildOnly)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$id = [Guid]::NewGuid().ToString('N')
$out = Join-Path $root ".codex/privacy/$id"
$logs = Join-Path $out 'logs'
[void][IO.Directory]::CreateDirectory($logs)
$watch = [Diagnostics.Stopwatch]::StartNew()
function Report([string]$state) {
    $line = '{0:o} privacy-v1 synthetic {1} {2} ms={3}' -f [DateTimeOffset]::UtcNow,$id,$state,$watch.ElapsedMilliseconds
    Add-Content -LiteralPath (Join-Path $logs 'checks.log') -Value $line -Encoding UTF8
    Write-Output $line
}
Report "start ps=$($PSVersionTable.PSVersion)"
Push-Location -LiteralPath $out
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $files = @(Get-ChildItem -LiteralPath (Join-Path $root 'observer/Privacy') -Recurse -File -Filter '*.cs' |
        Where-Object { $_.FullName -notmatch '[\\/]Bindings[\\/]' } | ForEach-Object FullName)
    $target = '/target:library'
    $binary = Join-Path $out 'Privacy.dll'
    if (!$BuildOnly) {
        $target = '/target:exe'
        $binary = Join-Path $out 'PrivacyChecks.exe'
        $files += @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | ForEach-Object FullName)
    }
    & $compiler /nologo /platform:x64 /langversion:5 /warnaserror /codepage:65001 /define:IMHELPER_APP $target "/out:$binary" @files
    if ($LASTEXITCODE) { throw 'Privacy build failed' }
    Report 'built'
    if (!$BuildOnly) {
        & $binary | ForEach-Object { Report $_ }
        if ($LASTEXITCODE) { throw 'Synthetic checks failed' }
        Report 'passed'
    }
} catch {
    Report 'failed'
    throw
} finally { Pop-Location }
