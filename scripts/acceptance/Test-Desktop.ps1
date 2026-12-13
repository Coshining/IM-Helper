#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{7,40}$')][string]$Revision)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$run = '{0:yyyyMMdd-HHmmss}-{1}' -f [DateTime]::Now, [Guid]::NewGuid().ToString('N').Substring(0,10)
$tree = Join-Path $root ".codex/acceptance/$run"
$log = Join-Path $root "logs/acceptance-$run.log"
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $log))
$timer = [Diagnostics.Stopwatch]::StartNew()

function Report([string]$message) {
    $line = '{0:o} ms={1} {2}' -f [DateTimeOffset]::Now, $timer.ElapsedMilliseconds, $message
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Output $line
}

function Check-Package {
    $runtime = @('plugins/weixin/reader.py', 'scripts/Test-WeixinProviders.ps1',
        '.codex/review/xiaoli/.git', '.venv/Scripts/python.exe')
    foreach ($model in @('ch_PP-OCRv5_det_mobile','ch_PP-OCRv5_rec_mobile','ch_ppocr_mobile_v2.0_cls_mobile')) {
        $runtime += ".venv/Lib/site-packages/rapidocr/models/$model.onnx"
    }
    foreach ($item in $runtime) {
        $exists = Test-Path -LiteralPath (Join-Path $tree $item)
        Report "package=$item present=$exists"
    }
    Report "host_uv=$([bool](Get-Command uv.exe -ErrorAction SilentlyContinue))"
}

try {
    Report "run=$run requested=$Revision ps=$($PSVersionTable.PSVersion) os=$([Environment]::OSVersion.Version)"
    $env:GIT_NO_LAZY_FETCH = '1'
    $env:UV_OFFLINE = '1'
    $commit = & git -C $root rev-parse --verify "$Revision^{commit}"
    if ($LASTEXITCODE -or $commit -notmatch '^[0-9a-f]{40}$') { throw 'Invalid local commit' }
    Report "revision=$commit"
    New-Item -ItemType Directory -Path $tree | Out-Null
    $archive = Join-Path $tree 'source.zip'
    & git -C $root archive --format=zip "--output=$archive" $commit
    if ($LASTEXITCODE) { throw 'Cannot export revision' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $tree)
    Check-Package
    $app = Join-Path $tree '.codex/observer/Observer.exe'
    if (Test-Path -LiteralPath $app) { throw 'Unexpected build artifact' }
    $build = Join-Path $tree 'scripts/Observer.ps1'
    Report "build=started sha256=$((Get-FileHash -LiteralPath $build).Hash)"
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $build -Action Build 2>&1 |
        ForEach-Object {
            if ($_ -match 'Build (compiler=CS\d{4}( source=[A-Za-z0-9_./\\(),-]+)?)$') { Report $Matches[1] }
        }
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $app -PathType Leaf)) { throw 'Clean build failed' }
    Report "build=passed sha256=$((Get-FileHash -LiteralPath $app).Hash)"
} catch {
    Report "failure line=$($_.InvocationInfo.ScriptLineNumber) type=$($_.Exception.GetType().Name)"
    exit 1
}
