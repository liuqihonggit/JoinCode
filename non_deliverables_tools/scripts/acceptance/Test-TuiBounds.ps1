#requires -Version 7.0
<#
.SYNOPSIS
    终端边界验收（TASK164 §5.1 A5）— 非 tty / 极小终端。

.DESCRIPTION
    A5-1 非 tty：stdin 重定向且无 -p 时，必须明确拒绝交互模式（退出码 3，提示未提供提示词），不得挂起。
    A5-2 极小终端：COLUMNS/LINES 压到 20/5 跑 tool tree，不得抛未处理异常。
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
$runDir = New-AcceptanceRunDir

# ── A5-1 非 tty 且无提示词 ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$p1 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @() -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(3) -Name "A5-1-non-tty"
$sw.Stop()
$msg1 = (Get-ProbeStdOut $p1) + (Get-ProbeStdErr $p1)
$a51 = (-not $p1.timedOut) -and ($p1.exitCode -eq 3) -and (-not (Test-TextContains $msg1 "Unhandled exception"))
Write-CaseResult -CaseId "A5-1" -Status $(if ($a51) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p1.stdoutPath `
    -Detail ("exit={0}；非 tty 必须明确拒绝而非挂起" -f $p1.exitCode)

# ── A5-2 极小终端 ──
$sw.Restart()
$p2 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ COLUMNS = "20"; LINES = "5" } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(0) -Name "A5-2-tiny-terminal"
$sw.Stop()
$msg2 = (Get-ProbeStdOut $p2) + (Get-ProbeStdErr $p2)
$a52 = (-not $p2.timedOut) -and ($p2.exitCode -eq 0) -and (-not (Test-TextContains $msg2 "Unhandled exception"))
Write-CaseResult -CaseId "A5-2" -Status $(if ($a52) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p2.stdoutPath `
    -Detail ("exit={0}；COLUMNS=20 LINES=5" -f $p2.exitCode)

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
