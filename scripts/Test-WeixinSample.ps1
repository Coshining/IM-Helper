#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Expected = ('IM' + [char]0x6D4B + [char]0x8BD5 + '123'),
    [ValidateRange(1, 20)][int]$ExpectedCount = 2,
    [ValidateSet(5, 7)][int]$Scale = 5
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$logDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'logs'
[void][System.IO.Directory]::CreateDirectory($logDir)
$logFile = Join-Path $logDir 'weixin-sample.log'

function Write-Result([string]$Message) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $Message
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
    Write-Output $line
}

function Wait-Operation($Operation, [Type]$ResultType) {
    $task = $asTask.MakeGenericMethod($ResultType).Invoke($null, @($Operation))
    if (-not $task.Wait(10000)) { throw 'OCR timeout' }
    $task.GetAwaiter().GetResult()
}

function Convert-SampleCrop([byte[]]$Green) {
    $width = 84
    $height = 90
    if ($Green.Length -ne $width * $height) { throw 'Expected 84x90 green channel' }
    $stride = $width * $Scale
    $pixels = [byte[]]::new($stride * $height * $Scale)
    for ($row = 0; $row -lt $height; $row++) {
        $offset = $row * $stride * $Scale
        for ($column = 0; $column -lt $width; $column++) {
            $value = ($Green[$row * $width + $column] - 100) * 1.25 + 128
            if ($row -ge 31 -and $row -lt 60) { $value = 255 }
            $gray = [byte][Math]::Truncate([Math]::Max(0.0, [Math]::Min(255.0, $value)))
            for ($copy = 0; $copy -lt $Scale; $copy++) {
                $pixels[$offset + $column * $Scale + $copy] = $gray
            }
        }
        for ($copy = 1; $copy -lt $Scale; $copy++) {
            [Array]::Copy($pixels, $offset, $pixels, $offset + $copy * $stride, $stride)
        }
    }
    $buffer = [System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions]::AsBuffer($pixels)
    $bitmapType::CreateCopyFromBuffer($buffer, $formatType::Gray8, $stride, ($height * $Scale))
}

function Read-Frame([byte[]]$Bytes) {
    $bitmap = Convert-SampleCrop $Bytes
    try {
        $result = Wait-Operation ($engine.RecognizeAsync($bitmap)) $resultType
        foreach ($row in $result.Lines) { $row.Text -replace '\s+', '' }
    } finally {
        $bitmap.Dispose()
    }
}

try {
    if (-not [Console]::IsInputRedirected) { throw 'Pipe one base64 84x90 green channel per line' }
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $formatType = [Windows.Graphics.Imaging.BitmapPixelFormat, Windows.Foundation, ContentType=WindowsRuntime]
    $bitmapType = [Windows.Graphics.Imaging.SoftwareBitmap, Windows.Foundation, ContentType=WindowsRuntime]
    $resultType = [Windows.Media.Ocr.OcrResult, Windows.Foundation, ContentType=WindowsRuntime]
    $language = [Windows.Globalization.Language, Windows.Foundation, ContentType=WindowsRuntime]::new('zh-CN')
    $engine = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]::TryCreateFromLanguage($language)
    if (-not $engine) { throw 'Missing zh-CN OCR' }
    $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    } | Select-Object -First 1

    Write-Result ('scale={0} expectedRows={1}' -f $Scale, $ExpectedCount)
    $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $frame = 0
    $passed = $true
    while ($null -ne ($encoded = [Console]::ReadLine())) {
        $frame++
        $rows = @(Read-Frame ([Convert]::FromBase64String($encoded)))
        $matched = 0
        $added = 0
        for ($index = 0; $index -lt $rows.Count; $index++) {
            if ($rows[$index] -ceq ($Expected -replace '\s+', '')) { $matched++ }
            if ($seen.Add(('{0}:{1}' -f $index, $rows[$index]))) { $added++ }
        }
        $passed = $passed -and $rows.Count -eq $ExpectedCount -and $matched -eq $ExpectedCount
        Write-Result ('frame={0} rows={1} matches={2} added={3} total={4}' -f
            $frame, $rows.Count, $matched, $added, $seen.Count)
    }
    if ($frame -lt 2 -or -not $passed -or $seen.Count -ne $ExpectedCount) { exit 1 }
} catch {
    Write-Result ('failedAt={0} error={1}' -f $_.InvocationInfo.ScriptLineNumber, $_.Exception.GetType().Name)
    exit 2
}
