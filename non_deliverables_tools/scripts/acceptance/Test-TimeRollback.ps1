#requires -Version 7.0
<#
.SYNOPSIS
    时间回拨验收（TASK164 §5.3 C1–C3）— 先探测接缝，无接缝则如实 SKIP。

.DESCRIPTION
    C0：JCC_CLOCK_MODE=Fake 下跑 tool tree，证明替换时钟不破坏启动（可执行的真实检查）。
    C1–C3：墙钟回拨/前跳需要「可驱动的 TimeProvider」。当前仓库只有固定初值的 FakeClockService
    与只读 ActiveRuntimeClock，没有 JCC_TEST_CLOCK_* 之类的驱动接缝；探测不到时 SKIP 并写明缺失位置，
    避免用单元测试伪造 exe 级结论。
.PARAMETER Exe
    jcc.exe 路径。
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

# ── C0：Fake 时钟不破坏启动 ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$p0 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ JCC_CLOCK_MODE = "Fake" } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(0) -Name "C0-fake-clock"
$sw.Stop()
$c0 = (-not $p0.timedOut) -and ($p0.exitCode -eq 0)
Write-CaseResult -CaseId "C0" -Status $(if ($c0) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p0.stdoutPath `
    -Detail ("JCC_CLOCK_MODE=Fake 启动 exit={0}" -f $p0.exitCode)

# ── 接缝探测：是否存在可驱动回拨/前跳的环境变量 ──
$sw.Restart()
$clockDirs = @(
    (Join-Path $repoRoot "modules/abstractions/abstractions_primitives_clock"),
    (Join-Path $repoRoot "modules/abstractions/infrastructure/time")
) | Where-Object { Test-Path $_ }
$hits = @()
foreach ($dir in $clockDirs) {
    $files = Get-ChildItem -Path $dir -Recurse -Filter *.cs -File -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty FullName
    if ($files) { $hits += ($files | Select-String -Pattern "JCC_TEST_CLOCK" -ErrorAction SilentlyContinue) }
}
$sw.Stop()
if ($hits.Count -eq 0) {
    $reason = "无 JCC_TEST_CLOCK_* 驱动接缝：FakeClockService 只有固定初值 + Advance/SetUtcNow（进程内 API），" +
              "ActiveRuntimeClock 只读；exe 级回拨/前跳无法驱动。待 P0 合并后按 TASK170 §3.4 增加 TestTimeProvider。"
    foreach ($id in @("C1", "C2", "C3")) {
        Write-CaseResult -CaseId $id -Status "SKIP" -DurationMs $sw.ElapsedMilliseconds -Evidence "N/A" -Detail $reason
    }
} else {
    Write-CaseResult -CaseId "C1" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence "N/A" `
        -Detail "检测到接缝但脚本尚未接入（需按 TASK170 §3.4 补齐断言）"
}

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
