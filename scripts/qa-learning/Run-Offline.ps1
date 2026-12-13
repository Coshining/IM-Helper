#requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$revision = '914aeec63e6f3e385df7d23881adb2a5e9ead5d5'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$run = Join-Path $PSScriptRoot ('logs/' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $run
$log = Join-Path $run 'result.log'
function Log([string]$line) {
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Host $line
}
Log "$(Get-Date -Format o) PS=$($PSVersionTable.PSVersion) OS=$([Environment]::OSVersion.Version) synthetic-only $revision"
Log "Evidence: $log"
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$oldFetch = $env:GIT_NO_LAZY_FETCH
$oldReplace = $env:GIT_NO_REPLACE_OBJECTS
$exitCode = 0
try {
    $env:TEMP = $env:TMP = $run
    $env:GIT_NO_LAZY_FETCH = $env:GIT_NO_REPLACE_OBJECTS = '1'
    if ((git -C $root branch --show-current) -ne 'codex/im-helper-dev') { throw 'Unexpected branch' }
    $base = 'observer/Learning'
    $archive = Join-Path $run 'source.zip'
    git -C $root -c core.autocrlf=false archive --format=zip "--output=$archive" $revision -- "$base/Cloud" "$base/Data"
    if ($LASTEXITCODE) { throw 'Offline source not available' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $run)
    $files = foreach ($name in 'Cloud/Assessment','Cloud/Bailian','Cloud/Cleanup','Cloud/CleanupRequests',
        'Cloud/Journal','Cloud/Workflow','Data/HistoryImport','Data/Ownership','Data/Samples') {
        $path = "$base/$name.cs"
        $file = Join-Path $run $path
        $blob = git -C $root rev-parse --verify "${revision}:$path"
        if ($LASTEXITCODE -or !$blob -or (git -C $root hash-object --no-filters -- $file) -ne $blob) {
            throw "Blob mismatch: $path"
        }
        Log "SOURCE $blob $path"
        $file
    }
    $qa = @('Harness.cs','ImportCases.cs','Transport.cs','RestartCases.cs','VersionCases.cs','PhoneCases.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe = Join-Path $run 'Probe.exe'
    $refs = 'System.Runtime.Serialization','System.Net.Http','System.Xml.Linq' | ForEach-Object { "/r:$_.dll" }
    & $compiler /nologo /langversion:5 /codepage:65001 /warnaserror /platform:x64 "/out:$exe" @refs @files @qa | ForEach-Object { Log $_ }
    if ($LASTEXITCODE) { throw 'Compiler failed' }
    foreach ($phase in @('import','submit','resume','version','cleanup','phone')) {
        & $exe $run $phase | ForEach-Object { Log $_ }
        if ($LASTEXITCODE -eq 2) { $exitCode = 2 }
        elseif ($LASTEXITCODE) { throw "Probe error: $phase" }
    }
    Log "$(Get-Date -Format o) DONE exit=$exitCode real-cloud=NOT_TESTED"
} catch {
    Log "ERROR $($_.Exception.Message)"
    throw
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    $env:GIT_NO_LAZY_FETCH = $oldFetch
    $env:GIT_NO_REPLACE_OBJECTS = $oldReplace
}
exit $exitCode
