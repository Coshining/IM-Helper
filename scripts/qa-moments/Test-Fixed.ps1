#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$revision = '12e2eb4a12daadedc7bfa883c406d04df480b64a'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$logs = Join-Path $PSScriptRoot 'logs'
foreach ($path in @($PSScriptRoot, $logs)) {
    if ([IO.Directory]::CreateDirectory($path).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unsafe path' }
}
$id = [Guid]::NewGuid().ToString('N')
$run = Join-Path $logs $id
New-Item -ItemType Directory -Path $run | Out-Null
$log = Join-Path $run 'results.log'
function Report([string]$line) {
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}

$exitCode = 1
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
    Report "run=$id revision=$revision utc=$([DateTime]::UtcNow.ToString('o'))"
    Report "PS=$($PSVersionTable.PSVersion) CLR=$([Environment]::Version) OS=$([Environment]::OSVersion.Version)"
    if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell' }
    $env:TEMP = $env:TMP = $run
    $paths = @('observer/Moments','observer/App/DesktopGate.cs','observer/App/Ports.cs','observer/Timeline.cs')
    $archive = Join-Path $run 'fixed.zip'
    & git --no-lazy-fetch --no-replace-objects -C $root -c core.autocrlf=false archive --format=zip "--output=$archive" $revision -- @paths
    if ($LASTEXITCODE) { throw 'Archive failed' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $run)
    $entries = @(& git --no-lazy-fetch --no-replace-objects -C $root ls-tree -r $revision -- @paths)
    if ($LASTEXITCODE -or !$entries.Count) { throw 'No fixed tree' }
    foreach ($entry in $entries) {
        if ($entry -notmatch '^100644 blob ([a-f0-9]{40})\t(observer/[A-Za-z0-9./]+\.cs)$') { throw 'Unexpected entry' }
        $expected = $Matches[1]
        $name = $Matches[2]
        $actual = & git --no-lazy-fetch -C $root hash-object --no-filters -- (Join-Path $run $name)
        if ($LASTEXITCODE -or $actual -ne $expected) { throw "Blob mismatch: $name" }
        Report "blob=$actual $name"
    }
    $files = @('Moments/Feed','Moments/Archive','Moments/Daily','Moments/FollowUp',
        'Moments/Window/Cell','Moments/Window/Poll','App/DesktopGate','App/Ports','Timeline',
        'Moments/PrivateSuggestion','Moments/UI/Center') | ForEach-Object { Join-Path $run "observer/$_.cs" }
    foreach ($file in @('Suite.cs','Increment.cs','Handoff.cs','Suggestion.cs','Comments.cs','Controls.cs','Editions.cs')) {
        $source = Join-Path $PSScriptRoot $file
        $files += $source
        Report "suite=$file sha256=$((Get-FileHash -LiteralPath $source).Hash)"
    }
    Report "script_sha256=$((Get-FileHash -LiteralPath $PSCommandPath).Hash)"
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    $dll = Join-Path $run 'Replay.dll'
    $refs = @('System','System.Core','System.Xml','System.Runtime.Serialization') | ForEach-Object { "/r:$framework\$_.dll" }
    & $compiler /noconfig /nologo /define:IMHELPER_APP /langversion:5 /codepage:65001 /warnaserror /target:library "/out:$dll" @refs @files |
        ForEach-Object { Report $_ }
    if ($LASTEXITCODE) { throw 'Compile failed' }
    $assembly = [Reflection.Assembly]::LoadFile($dll)
    $results = @($assembly.GetType('Replay', $true).GetMethod('Run').Invoke($null, @()))
    foreach ($line in $results) { Report $line }
    $pass = @($results -cmatch '^PASS ').Count
    $fail = @($results -cmatch '^FAIL ').Count
    $errors = @($results -cmatch '^ERROR ').Count
    Report "completed pass=$pass fail=$fail errors=$errors"
    if ($errors -or !$pass -or $pass + $fail -ne $results.Count) { throw 'Incomplete suite' }
    $exitCode = if ($fail) { 2 } else { 0 }
} catch {
    Report "infra_error=$($_.Exception.GetBaseException().GetType().Name) line=$($_.InvocationInfo.ScriptLineNumber)"
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
}
exit $exitCode
