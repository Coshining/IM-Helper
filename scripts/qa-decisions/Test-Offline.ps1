#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$revision = '12e2eb4a12daadedc7bfa883c406d04df480b64a'
$logs = Join-Path $root 'logs'
[void][IO.Directory]::CreateDirectory($logs)
if ((Get-Item -LiteralPath $logs).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Indirect log path' }
$name = 'qa-decisions-' + [guid]::NewGuid().ToString('D')
$log = Join-Path $logs "$name.log"
$work = Join-Path $logs $name
function Record([string]$Line) {
    [IO.File]::AppendAllText($log, $Line + [Environment]::NewLine, [Text.Encoding]::UTF8)
    Write-Host $Line
}
Record "start=$name utc=$([DateTime]::UtcNow.ToString('o')) product=$revision ps=$($PSVersionTable.PSVersion) os=$([Environment]::OSVersion.Version) offline=true"
try {
    if (Test-Path -LiteralPath $work) { throw 'Existing run directory' }
    [void][IO.Directory]::CreateDirectory($work)
    $files = @('Decisions/Contracts','Decisions/DecisionEngine','Decisions/Policy','Decisions/ReviewFlow',
        'Decisions/Submission','Decisions/Vault','Decisions/Desktop/WritePort','WeixinAdapter/Evidence',
        'Context/Store','Context/SessionBindings','Context/Local/Documents','Context/Local/Knowledge',
        'Context/Local/Pdf','Context/Skills/Packages','Context/Skills/Strategies','Replies/Managed/ManagedGrant') | ForEach-Object { "observer/$_.cs" }
    $zip = Join-Path $work 'fixed.zip'
    & git --no-lazy-fetch -c core.autocrlf=false -C $root archive --format=zip "--output=$zip" $revision -- @files
    if ($LASTEXITCODE -ne 0) { throw 'Cannot archive fixed sources' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $work)
    $sources = foreach ($relative in $files) {
        $path = Join-Path $work $relative
        $expected = & git --no-lazy-fetch -C $root rev-parse "${revision}:$relative"
        $actual = & git --no-lazy-fetch -C $root hash-object --no-filters -- $path
        if ($LASTEXITCODE -ne 0 -or !$expected -or $actual -ne $expected) { throw "Blob mismatch: $relative" }
        $path
    }
    Record "verifiedBlobs=$($sources.Count) framework=Framework64/v4.0.30319 lang=5"
    $tests = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | Sort-Object Name)
    foreach ($test in $tests) {
        Record "suite=$($test.Name) sha256=$((Get-FileHash -LiteralPath $test.FullName).Hash)"
        $sources += $test.FullName
    }
    $exe = Join-Path $work 'offline.exe'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $compiler /nologo /langversion:5 /codepage:65001 /platform:x64 /warnaserror+ /define:IMHELPER_APP `
        /r:System.Security.dll /r:System.Runtime.Serialization.dll /r:System.IO.Compression.dll `
        /r:System.IO.Compression.FileSystem.dll /r:System.Xml.Linq.dll "/out:$exe" @sources | ForEach-Object { Record $_ }
    if ($LASTEXITCODE -ne 0) { throw 'Compile failed' }
    Record 'build=0'
    & $exe (Join-Path $work 'synthetic') | ForEach-Object { Record $_ }
    $result = $LASTEXITCODE
    Record "exit=$result"
    exit $result
} catch {
    Record "infrastructure=$($_.Exception.Message)"
    exit 1
}
