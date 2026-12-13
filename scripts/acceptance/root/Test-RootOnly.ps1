#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
$run = 'root-' + [Guid]::NewGuid().ToString('N').Substring(0,12)
$out = Join-Path $root ".codex/acceptance/$run"
$log = Join-Path $root "logs/$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))
function Report([string]$text) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now,$text
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}
function Export-Tree([string]$sha,[string]$path) {
    $zip = Join-Path $out "$sha.zip"
    & git -C $root archive --format=zip "--output=$zip" $sha -- $path
    if ($LASTEXITCODE) { throw 'export' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$out)
    Report "source=$path revision=$sha"
}
try {
    Report "run=$run ps=$($PSVersionTable.PSVersion)"
    $env:GIT_NO_LAZY_FETCH = '1'
    New-Item -ItemType Directory -Path $out | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Export-Tree 'ac18c103370ef8d9cc4b9d33ecd45d436c22a86f' 'observer'
    Export-Tree '94d55a169dff83a89dff662886034b5f0d459286' 'scripts/app/RootOnly.cs'
    $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $refs = @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { '/r:' + (Join-Path $fx "WPF/$_.dll") }
    $refs += @('System.Security','System.Runtime.Serialization','System.IO.Compression','System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
    $argsList = @('/nologo','/codepage:65001','/platform:x64','/langversion:5','/warnaserror')
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $out 'observer') -File -Recurse -Filter '*.cs' | ForEach-Object FullName)
    $sources += Join-Path $out 'scripts/app/RootOnly.cs'
    $rsp = Join-Path $out 'sources.rsp'
    [IO.File]::WriteAllLines($rsp,[string[]]@($sources | ForEach-Object { '"' + $_ + '"' }),[Text.Encoding]::UTF8)
    $app = Join-Path $out 'RootOnly.exe'
    & "$fx/csc.exe" @argsList /define:IMHELPER_APP /main:RootOnly /target:winexe "/out:$app" @refs "@$rsp"
    if ($LASTEXITCODE) { throw 'build' }
    Report "build=passed sha256=$((Get-FileHash $app).Hash)"
    $test = Join-Path $out 'QueueChecks.exe'
    & "$fx/csc.exe" @argsList /target:exe "/out:$test" (Join-Path $PSScriptRoot 'QueueChecks.cs')
    if ($LASTEXITCODE) { throw 'probe' }
    Push-Location -LiteralPath $out
    try {
        & $test | ForEach-Object {
            if ($_ -notmatch '^(PASS|FAIL|ERROR) [a-zA-Z0-9_.=]+$') { throw 'unexpected result' }
            Report $_
        }
        Report "exit=$LASTEXITCODE"
        exit $LASTEXITCODE
    } finally { Pop-Location }
} catch {
    Report "error line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    exit 1
}
