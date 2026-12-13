param([switch]$BuildOnly)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$logs = Join-Path $root 'logs/context'
$null = New-Item -ItemType Directory -Path $logs -Force
$id = [guid]::NewGuid().ToString('N')
$clock = [Diagnostics.Stopwatch]::StartNew()
function Write-State([string]$State) {
    $line = '{0:o} {1} context-v1 {2} {3}ms' -f [DateTimeOffset]::Now,$id,$State,$clock.ElapsedMilliseconds
    Add-Content -LiteralPath (Join-Path $logs ('check-{0:yyyyMMdd}.log' -f (Get-Date))) -Value $line -Encoding UTF8
    Write-Output $line
}
Write-State 'begin'
Push-Location $root
try {
    $refs = @('System.Security','System.Runtime.Serialization','System.IO.Compression',
        'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
    $sources = @(Get-ChildItem 'observer/Context' -Recurse -Filter '*.cs' -File | ForEach-Object FullName)
    $sources += @(Get-ChildItem $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
    $out = Join-Path $logs "check-$id.dll"
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:library /platform:x64 /codepage:65001 /langversion:5 /warnaserror "/out:$out" @refs @sources
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    Write-State 'built'
    if (!$BuildOnly) {
        $null = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($out))
        [IMHelper.Context.Checks]::Run((Join-Path $logs $id), $root) | ForEach-Object { Write-State $_ }
    }
    Write-State 'pass'
} catch {
    Write-State ('fail-' + $_.Exception.GetType().Name)
    throw
} finally {
    if ($out -and (Test-Path -LiteralPath $out)) { Remove-Item -LiteralPath $out }
    Pop-Location
}
