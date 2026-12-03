#requires -Version 7.0
<#
.SYNOPSIS
    零件级故障注入验收（TASK164 §5.4 D3）— 先探测接缝，无接缝则如实 SKIP。

.DESCRIPTION
    需要 JCC_FAULT_AT 在零件解析/工厂唯一入口被消费。当前仓库尚无 FaultInjection 助手与调用点，
    脚本先做「接缝是否落地」的源码探测：
      命中 → 跑 D3a（请求期零件）、D3b（启动期零件）、D3c（不存在的零件不误伤）；
      未命中 → 三个 case 全部 SKIP，并打印待落地的文件与改动点，禁止用单元测试冒充 exe 级结论。
.PARAMETER Exe
    jcc.exe 路径。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$TimeoutSec = 60
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
New-AcceptanceRunDir | Out-Null

# ── 接缝探测（只看会承载注入的目录，避免全仓扫描拖慢） ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$scanDirs = @(
    (Join-Path $repoRoot "modules/abstractions"),
    (Join-Path $repoRoot "modules/composition")
) | Where-Object { Test-Path $_ }
$hits = @()
foreach ($dir in $scanDirs) {
    $files = Get-ChildItem -Path $dir -Recurse -Filter *.cs -File -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty FullName
    if ($files) { $hits += ($files | Select-String -Pattern "JCC_FAULT_AT|FaultInjection\.ThrowIfTargeted" -ErrorAction SilentlyContinue) }
}
$sw.Stop()

if ($hits.Count -eq 0) {
    $reason = "未落地 JCC_FAULT_AT 接缝：需新增 FaultInjection.ThrowIfTargeted(partId) 并在 NodeServiceResolver.TryResolve " +
              "（或等价唯一入口）加一行调用；该文件属 P0/A 所有权，本流只提供变更单。"
    foreach ($id in @("D3a", "D3b", "D3c")) {
        Write-CaseResult -CaseId $id -Status "SKIP" -DurationMs $sw.ElapsedMilliseconds -Evidence "N/A" -Detail $reason
    }
    exit 0
}

# ── 接缝已落地：跑三组注入 ──
$sw.Restart()
$pA = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") `
    -Environment @{ JCC_FAULT_AT = "part:query-pipeline:usd-budget-mw" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(1, 2, 10) -Name "D3a-request-part"
$sw.Stop()
$msgA = (Get-ProbeStdOut $pA) + (Get-ProbeStdErr $pA)
$d3a = (Test-TextContains $msgA "[FAULT]") -and (Test-TextContains $msgA "usd-budget-mw")
Write-CaseResult -CaseId "D3a" -Status $(if ($d3a) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $pA.stderrPath -Detail ("exit={0}" -f $pA.exitCode)

$sw.Restart()
$pB = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ JCC_FAULT_AT = "part:service/IFileSystem" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(1, 2) -Name "D3b-startup-part"
$sw.Stop()
$msgB = (Get-ProbeStdOut $pB) + (Get-ProbeStdErr $pB)
$d3b = ($pB.exitCode -ne 0) -and (Test-TextContains $msgB "[FAULT]") -and (Test-TextContains $msgB "IFileSystem")
Write-CaseResult -CaseId "D3b" -Status $(if ($d3b) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $pB.stderrPath -Detail ("exit={0}" -f $pB.exitCode)

$sw.Restart()
$pC = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ JCC_FAULT_AT = "part:does-not-exist" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) -Name "D3c-unknown-part"
$sw.Stop()
$d3c = ($pC.exitCode -eq 0)
Write-CaseResult -CaseId "D3c" -Status $(if ($d3c) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $pC.stdoutPath `
    -Detail ("未命中不得误伤；exit={0}" -f $pC.exitCode)

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
