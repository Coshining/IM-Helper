#requires -Version 5.1
param(
    [ValidateSet('ac18c10','12e2eb4')][string]$Product = '12e2eb4',
    [ValidateSet('Original','Extended')][string]$Group = 'Original'
)
$ErrorActionPreference = 'Stop'
$base = if ($Product -eq '12e2eb4') { '12e2eb4a12daadedc7bfa883c406d04df480b64a' } else { 'ac18c103370ef8d9cc4b9d33ecd45d436c22a86f' }
$original = 'ec04c36416c48a8f0e937bf28ed1961688553ed7'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$logs = Join-Path $PSScriptRoot 'logs'
$null = [IO.Directory]::CreateDirectory($logs)
if ((Get-Item -LiteralPath $logs).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected logs link' }
$run = [guid]::NewGuid().ToString('N')
$log = Join-Path $logs "$run.log"
$work = Join-Path $logs $run
$clock = [Diagnostics.Stopwatch]::StartNew()
function Record([string]$state) {
    $line = '{0:o} {1} {2}ms {3}' -f [DateTimeOffset]::Now,$run,$clock.ElapsedMilliseconds,$state
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}
Record "begin base=$base tests=$original group=$Group PS=$($PSVersionTable.PSVersion) OS=$([Environment]::OSVersion.Version) CLR=$([Environment]::Version)"
$null = New-Item -Path $work -ItemType Directory
$priorTemp = $env:TEMP
$priorTmp = $env:TMP
$priorFetch = $env:GIT_NO_LAZY_FETCH
$code = 2
try {
    $env:TEMP = $env:TMP = $work
    $env:GIT_NO_LAZY_FETCH = '1'
    $archive = Join-Path $work 'base.zip'
    & git --no-replace-objects -C $root archive --format=zip "--output=$archive" $base -- observer skills
    if ($LASTEXITCODE) { throw 'Missing pinned source' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $work)
    $suiteArchive = Join-Path $work 'original.zip'
    & git --no-replace-objects -C $root archive --format=zip "--output=$suiteArchive" $original -- 'scripts/qa-context/*.cs'
    if ($LASTEXITCODE) { throw 'Missing original assertions' }
    [IO.Compression.ZipFile]::ExtractToDirectory($suiteArchive, $work)
    $framework = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319"
    $refs = @('System.Security','System.Runtime.Serialization','System.IO.Compression',
        'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http','System.Web.Extensions') | ForEach-Object { "/r:$_.dll" }
    $refs += @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/r:$framework/WPF/$_.dll" }
    $inputs = @(Get-ChildItem -LiteralPath (Join-Path $work 'observer') -Recurse -File -Filter '*.cs')
    $tests = @(Get-ChildItem -LiteralPath (Join-Path $work 'scripts/qa-context') -File -Filter '*.cs')
    if ($tests.Count -ne 5) { throw 'Unexpected original suite' }
    $entry = 'Acceptance.Suite'
    if ($Group -eq 'Extended') {
        $entry = 'Acceptance.Extended'
        $extra = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'CandidateCases.cs')
        $tests += $extra
        Record ('extension-sha256=' + (Get-FileHash -LiteralPath $extra.FullName -Algorithm SHA256).Hash)
    }
    $rsp = Join-Path $work 'sources.rsp'
    $paths = ($inputs + $tests) | ForEach-Object { '"' + $_.FullName + '"' }
    [IO.File]::WriteAllLines($rsp,[string[]]$paths,[Text.Encoding]::UTF8)
    $out = Join-Path $work 'Acceptance.exe'
    & "$framework/csc.exe" /nologo /target:exe "/main:$entry" /platform:x64 /codepage:65001 /langversion:5 `
        /warnaserror /define:IMHELPER_APP "/out:$out" @refs "@$rsp"
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    Record "built product=$($inputs.Count) independent=$($tests.Count)"
    Push-Location -LiteralPath $work
    try {
        & $out | ForEach-Object { Record $_ }
        $code = $LASTEXITCODE
    } finally { Pop-Location }
    Record "exit=$code"
} catch {
    Record ('runner-error=' + $_.Exception.GetType().Name)
    throw
} finally {
    $env:TEMP = $priorTemp
    $env:TMP = $priorTmp
    $env:GIT_NO_LAZY_FETCH = $priorFetch
    $target = (Resolve-Path -LiteralPath $work).Path
    if ($target -ne (Join-Path $logs $run) -or (Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Unexpected temporary directory'
    }
    Remove-Item -LiteralPath $target -Recurse -Force
}
exit $code
