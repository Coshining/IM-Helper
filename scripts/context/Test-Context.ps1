param([switch]$BuildOnly, [switch]$Desktop, [switch]$ContextPrivacy)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$logs = Join-Path $root 'logs/context'
$null = New-Item -ItemType Directory -Path $logs -Force
$id = [guid]::NewGuid().ToString('N')
$clock = [Diagnostics.Stopwatch]::StartNew()
function Write-State([string]$State) {
    $line = '{0:o} {1} context-v1 {2} {3}ms' -f [DateTimeOffset]::Now,$id,$State,$clock.ElapsedMilliseconds
    Add-Content -LiteralPath (Join-Path $logs "check-$id.log") -Value $line -Encoding UTF8
    Write-Output $line
}
Write-State 'begin'
Push-Location $root
try {
    $refs = @('System.Security','System.Runtime.Serialization','System.IO.Compression',
        'System.IO.Compression.FileSystem','System.Xml.Linq','System.Net.Http') | ForEach-Object { "/r:$_.dll" }
    $sources = @(Get-ChildItem 'observer/Context' -Recurse -Filter '*.cs' -File | ForEach-Object FullName)
    if (!$BuildOnly) { $sources += @(Get-ChildItem $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName) }
    $out = Join-Path $logs "check-$id.dll"
    $target = '/target:library'
    if ($Desktop -or $ContextPrivacy) {
        if ($BuildOnly -and !$ContextPrivacy) { $target = '/target:winexe'; $out = Join-Path $logs "check-$id.exe" }
        $framework = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319"
        $refs += @('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/r:$framework/WPF/$_.dll" }
        $refs += '/define:IMHELPER_APP'
        $rsp = Join-Path $logs "$id.rsp"
        $files = @(Get-ChildItem 'observer' -Filter '*.cs' -File -Recurse)
        if ($ContextPrivacy) {
            Write-State 'context-binding-only'
            $files = @(Get-ChildItem 'observer/Context' -Recurse -Filter '*.cs' -File)
            $files += @(Get-ChildItem 'observer/Replies' -Filter '*.cs' -File | Where-Object Name -ne 'DesktopAdapter.cs')
            $files += @(Get-ChildItem 'observer/Decisions' -Filter '*.cs' -File)
            $files += @('Timeline','Audit','Diagnostics/LogRetention','App/Ports','App/ConsoleWindow','App/DesktopGate',
                'App/Privacy/Revocation','Privacy/DesktopRegistration','Privacy/IPrivacyCleaner','Privacy/PrivacyRegistry',
                'Privacy/PrivacyTarget','Privacy/Bindings/Context','Replies/Managed/IManagedReplies',
                'Decisions/Desktop/WritePort','Diagnostics/RetentionPolicy') | ForEach-Object { Get-Item -LiteralPath "observer/$_.cs" }
        }
        $paths = @($files | ForEach-Object { '"' + $_.FullName + '"' })
        if (!$BuildOnly) { $paths += @(Get-ChildItem $PSScriptRoot -Filter '*.cs' -File | ForEach-Object { '"' + $_.FullName + '"' }) }
        [IO.File]::WriteAllLines($rsp,[string[]]$paths,[Text.Encoding]::UTF8)
        $sources = @("@$rsp")
    }
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo $target /platform:x64 /codepage:65001 /langversion:5 /warnaserror "/out:$out" @refs @sources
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
    if ($rsp -and (Test-Path -LiteralPath $rsp)) { Remove-Item -LiteralPath $rsp }
    Pop-Location
}
