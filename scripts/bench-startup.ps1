<#
.SYNOPSIS
  jcc 启动耗时门禁 — 分「首跑 / 热跑」两档，超阈值即失败。

.DESCRIPTION
  为什么需要这个门禁：
  `jcc -p hi` 的启动耗时与**部署形态**强相关，同一个 commit 的两种产物能差 20 倍以上：

    Debug IL（461 文件 / 292MB）：每次冷读全部程序集 + JIT + 每文件过一次实时防护扫描
    Release NativeAOT（8 文件 / 130MB）：单个 exe，冷热都在 1s 内

  只测热跑会让「换回 Debug 部署」这类回归静默通过，所以这里两档都测，且首跑必须
  在进程数归零后立即执行（首次执行时文件尚未进页缓存 / 杀毒特征库）。

.PARAMETER Exe
  待测 jcc.exe。默认 artifacts/aot/jcc.exe（发布形态）。

.PARAMETER Runs
  热跑采样次数，取中位数。默认 3。

.PARAMETER ThresholdMs
  热跑门禁阈值（毫秒）。默认 2000。

.PARAMETER FirstRunThresholdMs
  首跑门禁阈值（毫秒）。默认 3000。

.PARAMETER SkipFirstRun
  仅测热跑（首跑阈值在调试机上噪声大时使用）。

.EXAMPLE
  .\scripts\bench-startup.ps1
  .\scripts\bench-startup.ps1 -Exe artifacts\bin\JoinCode\Debug\net10.0\jcc.exe -ThresholdMs 2000
#>
[CmdletBinding()]
param(
    [string]$Exe = "",
    [int]$Runs = 3,
    [int]$ThresholdMs = 2000,
    [int]$FirstRunThresholdMs = 3000,
    [switch]$SkipFirstRun
)

$ErrorActionPreference = 'Stop'
$rootDir = Split-Path $PSScriptRoot -Parent

if (-not $Exe) {
    $Exe = Join-Path $rootDir 'artifacts\aot\jcc.exe'
}
if (-not (Test-Path $Exe)) {
    Write-Host "找不到 jcc.exe: $Exe" -ForegroundColor Red
    Write-Host "  先发布：dotnet publish modules/apps/cli/JoinCode.csproj -c Release -r win-x64 -o artifacts/aot -p:SkipLocalPack=true -p:SelfContained=true" -ForegroundColor Yellow
    exit 2
}

$exeDir = Split-Path $Exe -Parent
$exeName = Split-Path $Exe -Leaf
$fileCount = @(Get-ChildItem $exeDir -File -Recurse).Count
$totalMB = [math]::Round((Get-ChildItem $exeDir -File -Recurse | Measure-Object -Property Length -Sum).Sum / 1MB, 1)

Write-Host ""
Write-Host "=== jcc 启动耗时门禁 ===" -ForegroundColor Cyan
Write-Host "  目标   : $Exe"
Write-Host "  形态   : $fileCount 个文件 / $totalMB MB"
Write-Host "  门禁   : 首跑 <= ${FirstRunThresholdMs}ms，热跑中位数 <= ${ThresholdMs}ms"
Write-Host ""

# 一次测量 = 起进程、等退出、记墙钟。用户感知的就是墙钟，不是进程内的打点，
# 所以这里不读 [TIMING]（既不设 JCC_DEBUG_TIMING，也不解析输出）。
function Measure-One {
    param([string[]]$Arguments)
    # 用调用运算符而不是 Start-Process：后者在 PATH 环境块含重复键的机器上会抛
    # "Item has already been added. Key in dictionary: 'Path'"，与本脚本目的无关。
    # stderr 落文件而不是 2>&1：PS 5.1 会把原生命令的 stderr 包成 NativeCommandError，
    # 在 ErrorActionPreference=Stop 下直接抛，而 jcc 启动期的 warn 日志是正常输出。
    $lastExit = 0
    $errFile = Join-Path $env:TEMP 'jcc-bench.err'
    # PS 5.1 把原生命令的 stderr 包成 NativeCommandError，在 Stop 语义下直接终止脚本；
    # 但 jcc 启动期的 warn（模型列表 401 之类）是正常输出，不是本脚本的失败。
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $elapsed = Measure-Command {
            & $Exe @Arguments 2> $errFile | Out-Null
            $lastExit = $LASTEXITCODE
        }
    } finally {
        $ErrorActionPreference = $prevEap
    }
    [pscustomobject]@{ Ms = [math]::Round($elapsed.TotalMilliseconds); ExitCode = $lastExit }
}

# 首跑必须在没有任何 jcc 进程时进行：并发的另一个实例会争 KV 租约，把耗时放大到分钟级
$running = @(Get-Process -Name 'jcc' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    Write-Host "警告: 有 $($running.Count) 个 jcc 进程在跑，首跑数据会失真（KV 租约争用）" -ForegroundColor Yellow
    Write-Host ""
}

$first = $null
if (-not $SkipFirstRun) {
    $first = Measure-One -Arguments @('-p','hi')
    $color = if ($first.Ms -le $FirstRunThresholdMs) { 'Green' } else { 'Red' }
    Write-Host ("  首跑 -p hi : {0}ms  (exit={1})" -f $first.Ms, $first.ExitCode) -ForegroundColor $color
}

# --version 是启动底座：只做参数解析就退出，用来区分「进程底座慢」与「引擎装配慢」
$ver = Measure-One -Arguments @('--version')
Write-Host ("  底座 --version: {0}ms" -f $ver.Ms) -ForegroundColor Gray

$samples = @()
for ($i = 1; $i -le $Runs; $i++) {
    $r = Measure-One -Arguments @('-p','hi')
    $samples += $r.Ms
    Write-Host ("  热跑 #{0}     : {1}ms  (exit={2})" -f $i, $r.Ms, $r.ExitCode) -ForegroundColor Gray
}
$sorted = $samples | Sort-Object
$median = $sorted[[int][math]::Floor($sorted.Count / 2)]

Write-Host ""
$failed = $false
if ($null -ne $first -and $first.Ms -gt $FirstRunThresholdMs) {
    Write-Host ("FAIL 首跑 {0}ms > {1}ms" -f $first.Ms, $FirstRunThresholdMs) -ForegroundColor Red
    $failed = $true
}
if ($median -gt $ThresholdMs) {
    Write-Host ("FAIL 热跑中位数 {0}ms > {1}ms" -f $median, $ThresholdMs) -ForegroundColor Red
    $failed = $true
}
if ($failed) {
    Write-Host "  提示: Debug IL 产物会稳定超阈值，这不是代码回归 —— 先确认测的是不是发布形态。" -ForegroundColor Yellow
    exit 1
}

Write-Host ("PASS 热跑中位数 {0}ms（min {1} / max {2}）" -f $median, $sorted[0], $sorted[-1]) -ForegroundColor Green
exit 0
