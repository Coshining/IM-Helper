#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Prepare','Vision','Selectors','Replay','Models','Runtime')][string]$Mode = 'Vision',
    [string]$GitDir,
    [string]$UvDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $root 'logs'
[void][IO.Directory]::CreateDirectory($logDir)
$log = Join-Path $logDir "providers-$Mode-$PID.log"

function Write-Check([string]$Message) {
    $entry = '{0:o} {1} {2}' -f [DateTimeOffset]::Now, $Mode, $Message
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $entry
    Write-Output $entry
}

function Confirm-Source([string]$Name, [string]$Repository, [string]$Revision) {
    $path = Join-Path $root ".codex/review/$Name"
    if (-not (Test-Path -LiteralPath $path) -and $Mode -eq 'Prepare') {
        & $gitExe -c http.sslBackend=openssl clone --no-checkout --depth=1 $Repository $path
        if ($LASTEXITCODE) { throw "Cannot clone $Name" }
        & $gitExe -C $path -c http.sslBackend=openssl fetch --depth=1 origin $Revision
        if ($LASTEXITCODE) { throw "Cannot fetch $Name" }
        & $gitExe -C $path checkout --detach $Revision
        if ($LASTEXITCODE) { throw "Cannot checkout $Name" }
    }
    $head = & $gitExe -C $path rev-parse HEAD
    if ($LASTEXITCODE -or $head -ne $Revision) { throw "Unexpected revision: $Name" }
    $changes = & $gitExe -C $path status --porcelain
    if ($LASTEXITCODE -or $changes) {
        throw "Unexpected checkout: $Name"
    }
}

Push-Location $root
try {
    Write-Check 'start'
    $gitExe = if ($GitDir) { Join-Path $GitDir 'git.exe' } else { 'git.exe' }
    $uvExe = if ($UvDir) { Join-Path $UvDir 'uv.exe' } else { 'uv.exe' }
    Confirm-Source 'xiaoli' 'https://github.com/wens6515/weixin-wechat-wxauto-ocr-xiaoli.git' '4d84abcd245210017e90a0c26c9d4a77a878651c'
    if ($Mode -eq 'Runtime') {
        $modelDir = '.venv/Lib/site-packages/rapidocr/models'
        foreach ($model in @('ch_PP-OCRv5_det_mobile','ch_PP-OCRv5_rec_mobile','ch_ppocr_mobile_v2.0_cls_mobile')) {
            if (-not (Test-Path -LiteralPath "$modelDir/$model.onnx" -PathType Leaf)) {
                throw 'Missing local model; run Prepare and Models first'
            }
        }
        Write-Check 'ready'
        exit 0
    }
    Confirm-Source 'pywechat' 'https://github.com/Hello-Mr-Crab/pywechat.git' '57f480794ee857302346c55dc49235145b9c2b05'
    if ($Mode -eq 'Prepare') {
        if (-not (Test-Path -LiteralPath '.venv/Scripts/python.exe')) {
            & $uvExe venv --python 3.12 .venv
            if ($LASTEXITCODE) { throw 'Cannot create environment' }
        }
        & $uvExe pip install --python .venv/Scripts/python.exe --only-binary :all: 'pillow==12.3.0' 'numpy==2.5.2' 'rapidocr==3.9.2' 'onnxruntime==1.30.0' 'packaging>=23.2'
    } else {
        & $uvExe run --offline --python .venv/Scripts/python.exe -- scripts/providers.py $Mode $log
    }
    $result = $LASTEXITCODE
    Write-Check "exit=$result"
    exit $result
} catch {
    Write-Check ("failedAt={0}" -f $_.InvocationInfo.ScriptLineNumber)
    throw
} finally {
    Pop-Location
}
