#requires -Version 7.0
<#
.SYNOPSIS
    时间回拨/前跳验收（TASK164 §5.3 C1–C3）— 真机驱动 JCC_TEST_CLOCK_*。

.DESCRIPTION
    接缝：`Infrastructure.Time.TestTimeProvider`（环境变量驱动）+ `ClockSeam.SelfCheckAsync`
    （组合根唯一解析点；启用时用生产同一份 ActiveRuntimeClock 判定逻辑走两次推进）。
    承载命令用 `tool tree`：它走 RunSubCommandAsync，且不需要 LLM。

    case：
      C0  JCC_CLOCK_MODE=Fake 启动不破坏命令（既有行为，保留作对照）。
      C1  JCC_TEST_CLOCK_ROLLBACK_MS=3600000 → 打点 [CLOCK] wall-rollback count≥1，
          activeMs>0（回拨后已累计活跃时长仍在，不倒退）。
      C2  JCC_TEST_CLOCK_JUMP_MS=10800000 → 打点 [CLOCK] suspended，totalMs≥3h（判为挂起缺口）。
      C3  两者同时 → 进程 60s 内退出、exit=0、无 active-regressed / 未处理异常。
      C4  `-p` 主路径（走 EngineSessionFactory，不经过 RunSubCommandAsync）同样命中
          [CLOCK] wall-rollback，证明接缝接在真正跑会话的入口上。

    未覆盖：C1「不触发超时/不重复计费」需要真实长任务与计费链路，`tool tree` 不产生计费，
    该路径登记在 TASK171 §3。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER TimeoutSec
    单条用例硬超时（默认 30s）。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$TimeoutSec = 30
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
New-AcceptanceRunDir | Out-Null

# ── C0：Fake 时钟不破坏启动（既有行为对照） ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$p0 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ JCC_CLOCK_MODE = "Fake" } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(0) -Name "C0-fake-clock"
$sw.Stop()
$c0 = (-not $p0.timedOut) -and ($p0.exitCode -eq 0)
Write-CaseResult -CaseId "C0" -Status $(if ($c0) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p0.stdoutPath `
    -Detail ("JCC_CLOCK_MODE=Fake 启动 exit={0}" -f $p0.exitCode)

# ── 接缝探测：ClockSeam 必须存在，否则 C1–C3 只能是 SKIP ──
$seamFile = Join-Path $repoRoot "modules/abstractions/infrastructure/time/ClockSeam.cs"
$providerFile = Join-Path $repoRoot "modules/abstractions/infrastructure/time/TestTimeProvider.cs"
if (-not (Test-Path $seamFile) -or -not (Test-Path $providerFile)) {
    $reason = "未找到 TestTimeProvider/ClockSeam 接缝（modules/abstractions/infrastructure/time/），C1–C3 无法驱动。"
    foreach ($id in @("C1", "C2", "C3")) {
        Write-CaseResult -CaseId $id -Status "SKIP" -DurationMs 0 -Evidence "N/A" -Detail $reason
    }
    if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
    exit 0
}

# ── C1：墙钟回拨 1 小时 ──
$sw.Restart()
$p1 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ JCC_DEBUGLOG = "1"; JCC_TEST_CLOCK_ROLLBACK_MS = "3600000" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) -Name "C1-wall-rollback"
$sw.Stop()
$msg1 = (Get-ProbeStdOut $p1) + (Get-ProbeStdErr $p1)
$m1 = [regex]::Match($msg1, '\[CLOCK\] wall-rollback count=(\d+) rollbackMs=(\d+) activeMs=(\d+)')
$c1 = (-not $p1.timedOut) -and ($p1.exitCode -eq 0) -and $m1.Success `
    -and ([int]$m1.Groups[1].Value -ge 1) -and ([int]$m1.Groups[3].Value -gt 0)
Write-CaseResult -CaseId "C1" -Status $(if ($c1) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p1.stderrPath `
    -Detail $(if ($m1.Success) {
        "exit={0} 回拨计数={1} 活跃={2}ms" -f $p1.exitCode, $m1.Groups[1].Value, $m1.Groups[3].Value
    } else {
        "exit={0} 未命中 [CLOCK] wall-rollback 打点" -f $p1.exitCode
    })

# ── C2：墙钟与单调钟前跳 3 小时 ──
$sw.Restart()
$p2 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ JCC_DEBUGLOG = "1"; JCC_TEST_CLOCK_JUMP_MS = "10800000" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) -Name "C2-wall-jump"
$sw.Stop()
$msg2 = (Get-ProbeStdOut $p2) + (Get-ProbeStdErr $p2)
$m2 = [regex]::Match($msg2, '\[CLOCK\] suspended gapMs=(\d+) totalMs=(\d+)')
# 一次前跳只能记一次缺口：totalMs 必须落在 [jump, jump + 宽限] 内。原先只断言 ≥3h，
# 接缝把 3h 报成 6h（21600050ms）也照样通过 —— 分不清「单次累计」和「重复累计」。
$jumpMs = 10800000
$toleranceMs = 5000
$c2 = (-not $p2.timedOut) -and ($p2.exitCode -eq 0) -and $m2.Success `
    -and ([long]$m2.Groups[2].Value -ge $jumpMs) -and ([long]$m2.Groups[2].Value -le ($jumpMs + $toleranceMs))
Write-CaseResult -CaseId "C2" -Status $(if ($c2) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p2.stderrPath `
    -Detail $(if ($m2.Success) {
        "exit={0} 挂起累计={1}ms（注入 {2}ms，只许记一次，上限 {3}ms）" -f $p2.exitCode, $m2.Groups[2].Value, $jumpMs, ($jumpMs + $toleranceMs)
    } else {
        "exit={0} 未命中 [CLOCK] suspended 打点" -f $p2.exitCode
    })

# ── C3：回拨 + 前跳同时发生 ──
$sw.Restart()
$p3 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{
        JCC_DEBUGLOG               = "1"
        JCC_TEST_CLOCK_ROLLBACK_MS = "3600000"
        JCC_TEST_CLOCK_JUMP_MS     = "10800000"
    } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) -Name "C3-both"
$sw.Stop()
$msg3 = (Get-ProbeStdOut $p3) + (Get-ProbeStdErr $p3)
$regressed = Test-TextContains $msg3 "active-regressed"
$unhandled = (Test-TextContains $msg3 "Unhandled exception") -or (Test-TextContains $msg3 "未处理的异常")
$c3 = (-not $p3.timedOut) -and ($p3.exitCode -eq 0) -and (-not $regressed) -and (-not $unhandled)
Write-CaseResult -CaseId "C3" -Status $(if ($c3) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p3.stderrPath `
    -Detail ("exit={0} 倒退={1} 未处理异常={2}" -f $p3.exitCode, $regressed, $unhandled)

# ── C4：`-p` 主路径（EngineSessionFactory）也要命中接缝 ──
# 本机无 LLM 凭据时 -p 以 exit=10 结束；关键判据是 [CLOCK] 打点，而不是业务是否出话。
$sw.Restart()
$p4 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") `
    -Environment @{ JCC_DEBUGLOG = "1"; JCC_TEST_CLOCK_ROLLBACK_MS = "3600000" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0, 10) -Name "C4-p-path"
$sw.Stop()
$msg4 = (Get-ProbeStdOut $p4) + (Get-ProbeStdErr $p4)
$m4 = [regex]::Match($msg4, '\[CLOCK\] wall-rollback count=(\d+)')
$c4 = (-not $p4.timedOut) -and (@(0, 10) -contains $p4.exitCode) -and $m4.Success `
    -and (-not (Test-TextContains $msg4 "active-regressed"))
Write-CaseResult -CaseId "C4" -Status $(if ($c4) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p4.stderrPath `
    -Detail $(if ($m4.Success) {
        "exit={0} -p 路径回拨计数={1}" -f $p4.exitCode, $m4.Groups[1].Value
    } else {
        "exit={0} 未命中 [CLOCK] wall-rollback 打点（-p 路径未接缝）" -f $p4.exitCode
    })

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
