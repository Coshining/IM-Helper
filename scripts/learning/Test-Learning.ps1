#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$logs = New-Item -ItemType Directory -Force -Path (Join-Path $root 'logs')
$log = Join-Path $logs.FullName ('learning-check-{0:yyyyMMdd}.log' -f (Get-Date))
$run = [guid]::NewGuid().ToString('N')
$build = New-Item -ItemType Directory -Path (Join-Path $root ".codex/learning/$($run.Substring(0,12))") -Force
$exe = Join-Path $build.FullName 'LearningChecks.exe'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$refs = @('System.Security','System.Runtime.Serialization','System.Net.Http','System.Xml.Linq','System.Windows.Forms','System.Drawing') | ForEach-Object { "/r:$_.dll" }
$module = @(Get-ChildItem -Path (Join-Path $root 'observer/Learning') -Recurse -File -Filter '*.cs').FullName
$privacy = @('IPrivacyCleaner','PrivacyTarget','PrivacyRegistry','DesktopRegistration','Bindings/Learning') | ForEach-Object {
    Join-Path $root "observer/Privacy/$_.cs"
}
$privacy += Join-Path $root 'observer/App/Privacy/Revocation.cs'
$files = @($module | Where-Object { [IO.Path]::GetFileName($_) -ne 'DesktopAdapter.cs' }) + $privacy + @(Get-ChildItem -Path $PSScriptRoot -Recurse -File -Filter '*.cs').FullName
"$(Get-Date -Format o) $run PS $($PSVersionTable.PSVersion) offline mock only" | Add-Content $log
& $compiler /nologo /langversion:5 /codepage:65001 /warnaserror /target:library "/out:$($build.FullName)/Learning.dll" @refs @module | Tee-Object -Variable result
$result | Add-Content $log
if ($LASTEXITCODE) { throw 'Production build failed' }
& $compiler /nologo /define:IMHELPER_APP /langversion:5 /codepage:65001 /warnaserror /platform:x64 "/out:$exe" @refs @files | Tee-Object -Variable result
$result | Add-Content $log
if ($LASTEXITCODE) { throw 'Learning compile failed' }
& $exe $build.FullName | Tee-Object -Variable result
$result | Add-Content $log
if ($LASTEXITCODE) { throw 'Learning checks failed' }
"$(Get-Date -Format o) $run PASS" | Add-Content $log
