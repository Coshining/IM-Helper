#requires -Version 5.1
param()
$ErrorActionPreference = 'Stop'
$base = 'ac18c103370ef8d9cc4b9d33ecd45d436c22a86f'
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
Record "begin base=$base PS=$($PSVersionTable.PSVersion) OS=$([Environment]::OSVersion.Version) CLR=$([Environment]::Version)"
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
    $framework = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319"
    $refs = @('System.Security','System.Runtime.Serialization','System.IO.Compression',
        'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http','System.Web.Extensions') | ForEach-Object { "/r:$_.dll" }
    $refs += @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/r:$framework/WPF/$_.dll" }
    $inputs = @(Get-ChildItem -LiteralPath (Join-Path $work 'observer') -Recurse -File -Filter '*.cs')
    $tests = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs')
    $rsp = Join-Path $work 'sources.rsp'
    $paths = ($inputs + $tests) | ForEach-Object { '"' + $_.FullName + '"' }
    [IO.File]::WriteAllLines($rsp,[string[]]$paths,[Text.Encoding]::UTF8)
    $out = Join-Path $work 'Acceptance.exe'
    & "$framework/csc.exe" /nologo /target:exe /main:Acceptance.Suite /platform:x64 /codepage:65001 /langversion:5 `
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
