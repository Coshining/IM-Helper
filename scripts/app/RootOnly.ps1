#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(ParameterSetName='Build')][switch]$BuildOnly,
    [Parameter(ParameterSetName='Manual',Mandatory=$true)][switch]$OpenManualWindow
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$product = 'ac18c103370ef8d9cc4b9d33ecd45d436c22a86f'
$entry = '94d55a169dff83a89dff662886034b5f0d459286'
$run = [Guid]::NewGuid().ToString('N')
$tree = Join-Path $root ".codex/root-only/$run"
$log = Join-Path $root "logs/root-only-$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))
function Report([string]$state) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $state
    Add-Content -LiteralPath $log -Value $line -Encoding UTF8
    Write-Output $line
}
function Export-Source([string]$revision, [string[]]$paths) {
    $zip = Join-Path $tree "$revision.zip"
    & git -C $root archive --format=zip "--output=$zip" $revision -- @paths
    if ($LASTEXITCODE) { throw 'Local archive unavailable' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $tree)
}
try {
    Report "request product=$product entry=$entry"
    $env:GIT_NO_LAZY_FETCH = '1'
    $env:GIT_NO_REPLACE_OBJECTS = '1'
    [void](New-Item -ItemType Directory -Path $tree)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Export-Source $product @('observer','scripts/Observer.ps1')
    Export-Source $entry @('scripts/app/RootOnly.cs')
    $original = Join-Path $tree 'scripts/Observer.ps1'
    & powershell.exe -NoProfile -NonInteractive -File $original -Action Build | Out-Null
    if ($LASTEXITCODE) { throw 'Fixed product build failed' }
    Report 'product-built'
    $bin = Join-Path $tree '.codex/observer'
    $response = Join-Path $bin 'root-only.rsp'
    $sources = Get-ChildItem -LiteralPath (Join-Path $tree 'observer') -Filter '*.cs' -File -Recurse |
        Where-Object { $_.Name -ne 'Program.cs' } | ForEach-Object { '"' + $_.FullName + '"' }
    $sources += '"' + (Join-Path $tree 'scripts/app/RootOnly.cs') + '"'
    [IO.File]::WriteAllLines($response, [string[]]$sources, [Text.Encoding]::UTF8)
    $exe = Join-Path $bin 'RootOnly.exe'
    $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/r:$fx/WPF/$_.dll" }
    $refs += @('System.Security','System.Runtime.Serialization','System.IO.Compression',
        'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
    & "$fx/csc.exe" /nologo /define:IMHELPER_APP /langversion:5 /codepage:65001 /target:winexe /platform:x64 `
        /warnaserror /main:RootOnly "/out:$exe" @refs "@$response" | ForEach-Object {
        if ($_ -match '\b(CS\d{4})\b') { Report "compiler=$($Matches[1])" }
    }
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Root-only build failed' }
    Report 'root-only-built'
    if (!$OpenManualWindow) { Report 'build-only no-launch'; return }
    $app = Start-Process -FilePath $exe -WorkingDirectory $tree -ArgumentList 'ManualRootOnly' -WindowStyle Normal -PassThru
    if ($app.WaitForExit(900)) { throw 'Manual window exited early' }
    Report 'manual-window-started'
} catch {
    Report "failed line=$($_.InvocationInfo.ScriptLineNumber)"
    throw
}
