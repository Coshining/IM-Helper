#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
$logs = [IO.Directory]::CreateDirectory((Join-Path $root 'logs'))
$log = Join-Path $logs.FullName 'weixin-single-offline.log'
function Trace([string]$status) {
    Add-Content -LiteralPath $log -Encoding UTF8 -Value ('{0:o} {1}' -f [DateTimeOffset]::Now,$status)
    Write-Output $status
}

Trace 'single synthetic start'
try {
    $bin = [IO.Directory]::CreateDirectory((Join-Path $root '.codex/weixin-single')).FullName
    $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $csc = Join-Path $fx 'csc.exe'
    $strict = @('/nologo','/platform:x64','/warn:4','/warnaserror+','/langversion:5','/codepage:65001')
    $exe = Join-Path $bin 'SingleChecks.exe'
    $unit = Join-Path $root 'observer/WeixinAdapter/SingleTest'
    $sources = @(Get-ChildItem -LiteralPath $unit,$PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
    & $csc @strict /define:SINGLE_OFFLINE /target:exe "/out:$exe" @sources
    if ($LASTEXITCODE) { throw 'synthetic compile failed' }
    & $exe
    if ($LASTEXITCODE) { throw 'synthetic checks failed' }
    $id = [Guid]::NewGuid().ToString('N')
    $workers = @(1..4 | ForEach-Object {
        Start-Process -FilePath $exe -ArgumentList @($id, $_.ToString()) -WindowStyle Hidden -PassThru
    })
    foreach ($worker in $workers) { $worker.WaitForExit() }
    $codes = ($workers | ForEach-Object { $_.ExitCode } | Sort-Object) -join ','
    if ($codes -ne '0,3,3,3') { throw 'process race failed' }
    & $exe $id 5
    if ($LASTEXITCODE -ne 3) { throw 'restart check failed' }
    Trace 'four processes one winner; restart denied'
    Trace 'single synthetic pass'

    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object {
        '/r:' + (Join-Path $fx "WPF/$_.dll")
    }
    $refs += @('System.Security','System.Runtime.Serialization','System.IO.Compression',
        'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
    $rsp = Join-Path $bin 'observer.rsp'
    $all = @(Get-ChildItem -LiteralPath (Join-Path $root 'observer') -Recurse -Filter '*.cs' -File |
        ForEach-Object { '"' + $_.FullName + '"' })
    [IO.File]::WriteAllLines($rsp,[string[]]$all,[Text.Encoding]::UTF8)
    & $csc @strict /define:IMHELPER_APP /target:winexe "/out:$bin/CompileOnly.exe" @refs "@$rsp"
    if ($LASTEXITCODE) { throw 'observer compile failed' }
    Trace "observer compile-only pass files=$($all.Count)"
} catch {
    Trace "failed line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
}
