#requires -Version 5.1
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$baseline = 'ac18c103370ef8d9cc4b9d33ecd45d436c22a86f'
$logDirectory = Join-Path $repoRoot 'logs'
$logFile = Join-Path $logDirectory 't14-isolation.log'
$runRoot = Join-Path ([IO.Path]::GetTempPath()) ('im-helper-t14-' + [Guid]::NewGuid().ToString('N'))
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$failureStage = '启动前准备'

function Write-Log([string]$Message) {
    Add-Content -LiteralPath $logFile -Encoding UTF8 -Value ('{0:o} {1}' -f [DateTimeOffset]::Now, $Message)
}

function Export-Baseline([string]$RelativePath) {
    $spec = '{0}:{1}' -f $baseline, $RelativePath
    $text = & git -C $repoRoot show $spec
    if ($LASTEXITCODE -ne 0) { throw "固定提交源码读取失败：$RelativePath" }
    $destination = Join-Path $runRoot $RelativePath
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
    [IO.File]::WriteAllText($destination, (($text -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
}

function Compile([string]$OutputPath, [string[]]$Sources, [string[]]$Options) {
    $references = @('UIAutomationClient', 'UIAutomationTypes', 'WindowsBase') |
        ForEach-Object { '/r:' + (Join-Path $wpf ($_ + '.dll')) }
    $references += @('System.Security', 'System.Runtime.Serialization', 'System.IO.Compression',
        'System.IO.Compression.FileSystem', 'System.Xml.Linq', 'System.Net.Http') | ForEach-Object { '/r:' + $_ + '.dll' }
    & $compiler /nologo /langversion:5 /codepage:65001 /platform:x64 /warnaserror "/out:$OutputPath" @Options @references @Sources
    if ($LASTEXITCODE -ne 0) { throw "编译失败：$OutputPath" }
}

try {
    [void][IO.Directory]::CreateDirectory($logDirectory)
    [IO.File]::WriteAllText($logFile, '', (New-Object Text.UTF8Encoding($false)))
    [void][IO.Directory]::CreateDirectory($runRoot)
    Write-Log "T14 开始 baseline=$baseline temp=$runRoot"

    $fixed = (& git -C $repoRoot rev-parse "$baseline^{commit}").Trim()
    if ($LASTEXITCODE -ne 0 -or $fixed -ne $baseline) { throw "固定源码提交不匹配：$fixed" }
    if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw '未找到 .NET Framework x64 编译器' }

    $sourceFiles = @('observer/Extensions/Package.cs', 'observer/Extensions/Controls.cs',
        'observer/Extensions/Wire/Codec.cs', 'observer/Extensions/Wire/Rpc.cs',
        'observer/Extensions/Wire/Bindings.g.cs', 'observer/Extensions/Runtime/Observation.cs',
        'observer/Extensions/Runtime/ProcessSource.cs', 'sdk/process/Example.cs', 'sdk/process/Simulation.cs')
    foreach ($sourceFile in $sourceFiles) { Export-Baseline $sourceFile }
    $testSources = @((Join-Path $PSScriptRoot 'T14Isolation.cs'), (Join-Path $PSScriptRoot 'SyntheticPlugin.cs'))
    $wireSources = @('observer/Extensions/Wire/Codec.cs', 'observer/Extensions/Wire/Rpc.cs',
        'observer/Extensions/Wire/Bindings.g.cs') | ForEach-Object { Join-Path $runRoot $_ }
    $extensionSources = @('observer/Extensions/Package.cs', 'observer/Extensions/Controls.cs',
        'observer/Extensions/Runtime/Observation.cs', 'observer/Extensions/Runtime/ProcessSource.cs') |
        ForEach-Object { Join-Path $runRoot $_ }
    $sdkSources = @('sdk/process/Example.cs', 'sdk/process/Simulation.cs') | ForEach-Object { Join-Path $runRoot $_ }
    $probe = Join-Path $runRoot 'Probe.exe'
    $check = Join-Path $runRoot 'T14Isolation.exe'
    $synthetic = Join-Path $runRoot 'SyntheticPlugin.exe'
    $simulation = Join-Path $runRoot 'Simulation.exe'

    $failureStage = '固定提交源码编译'
    Write-Log "编译 fixed commit sources=$($sourceFiles -join ',')"
    Compile $probe ($wireSources + $sdkSources) @('/target:exe')
    Compile $synthetic ($wireSources + $testSources[1]) @('/target:exe')
    Compile $check ($wireSources + $extensionSources + @($testSources[0])) @('/target:exe')
    Copy-Item -LiteralPath $probe -Destination $simulation

    $failureStage = '四项隔离场景执行'
    Write-Log '执行四项合成离线验收'
    $scenarioOutput = & $check $runRoot 2>&1
    $checkExit = $LASTEXITCODE
    foreach ($line in $scenarioOutput) { Write-Output $line; Write-Log ([string]$line) }
    if ($checkExit -ne 0) { throw "T14 场景失败，检查失败阶段输出，退出码=$checkExit" }

    Write-Log 'T14 通过 4/4'
    Write-Output "T14 通过：固定源码 $baseline；脚本 scripts/plugin-qa/Test-T14.ps1；日志 logs/t14-isolation.log"
}
catch {
    Write-Log "失败位置：$failureStage；错误：$($_.Exception.Message)"
    throw
}
finally {
    if (Test-Path -LiteralPath $runRoot) { Remove-Item -LiteralPath $runRoot -Recurse -Force }
}
