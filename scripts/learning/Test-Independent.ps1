#requires -Version 5.1
[CmdletBinding()]
param([switch]$ImportOnly, [switch]$Extended)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$logs = New-Item -ItemType Directory -Force -Path (Join-Path $root 'logs')
$log = Join-Path $logs.FullName ('learning-qa-{0:yyyyMMdd}.log' -f (Get-Date))
$run = [guid]::NewGuid().ToString('N')
$revision = if ($Extended) { 'ccc09e8' } else { '8bec280' }
"$(Get-Date -Format o) $run $revision QA current Learning synthetic mock only" | Add-Content $log
$build = New-Item -ItemType Directory -Path (Join-Path $root ".codex/learning/$run") -Force
$env:GIT_NO_LAZY_FETCH = '1'
$env:GIT_NO_REPLACE_OBJECTS = '1'
$archive = Join-Path $build.FullName 'qa.zip'
git -C $root -c core.autocrlf=false archive --format=zip "--output=$archive" $revision -- 'scripts/qa-learning/*.cs'
if ($LASTEXITCODE) { throw 'Local QA source unavailable' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($archive, $build.FullName)
$qa = @(Get-ChildItem -Path (Join-Path $build.FullName 'scripts/qa-learning') -File -Filter '*.cs').FullName
$files = @(Get-ChildItem -Path (Join-Path $root 'observer/Learning/Cloud'),(Join-Path $root 'observer/Learning/Data') -File -Filter '*.cs').FullName
$exe = Join-Path $build.FullName 'Probe.exe'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$refs = 'System.Runtime.Serialization','System.Net.Http','System.Xml.Linq' | ForEach-Object { "/r:$_.dll" }
& $compiler /nologo /langversion:5 /codepage:65001 /warnaserror /platform:x64 "/out:$exe" @refs @files @qa | Tee-Object -Variable result
$result | Add-Content $log
if ($LASTEXITCODE) { throw 'Independent compile failed' }
$phases = @('import','submit','resume','version','cleanup')
if ($Extended) { $phases += 'phone' }
foreach ($phase in $phases) {
    & $exe $build.FullName $phase | Tee-Object -Variable result
    $result | Add-Content $log
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    if ($ImportOnly) { break }
}
"$(Get-Date -Format o) $run PASS" | Add-Content $log
