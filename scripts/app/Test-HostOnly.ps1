#requires -Version 5.1
param([Parameter(Mandatory=$true)][ValidatePattern('^[0-9a-f]{7,40}$')][string]$Revision)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$run = [Guid]::NewGuid().ToString('N')
$tree = Join-Path $root ('.codex/host-' + $run.Substring(0,12))
$log = Join-Path $root "logs/host-only-$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))
function Report([string]$state) {
    $line = '{0:o} host-only no-decision-binding {1}' -f [DateTimeOffset]::Now, $state
    Add-Content -LiteralPath $log -Value $line -Encoding UTF8
    Write-Output $line
}
try {
    Report 'request'
    $env:GIT_NO_LAZY_FETCH = '1'
    $commit = git -C $root rev-parse --verify "$Revision^{commit}"
    if ($LASTEXITCODE -or $commit -notmatch '^[a-f0-9]{40}$') { throw 'Invalid revision' }
    Report "revision=$commit"
    [void](New-Item -ItemType Directory -Path $tree)
    $archive = Join-Path $tree 'host.zip'
    & git -C $root archive --format=zip "--output=$archive" $commit -- observer scripts/Observer.ps1 scripts/app/DesktopCheck.cs ':(exclude)observer/Privacy/Bindings/Decisions.cs'
    if ($LASTEXITCODE) { throw 'Archive failed' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $tree)
    & powershell.exe -NoProfile -File (Join-Path $tree 'scripts/Observer.ps1') -Action AppCheck
    $code = $LASTEXITCODE
    Get-ChildItem -LiteralPath (Join-Path $tree '.codex/observer') -Recurse -Filter 'observer.log' | ForEach-Object {
        Get-Content -LiteralPath $_.FullName -Encoding UTF8 | Where-Object { $_ -match '(privacy|workspace|app)_check_(passed|failed)|privacy_failure' }
    }
    if ($code) { throw 'Isolated host-only checks failed' }
    Report 'passed'
} catch { Report 'failed'; throw }
