#requires -Version 7.0
<#
.SYNOPSIS
    任务文档状态门禁验收 — 验证 TASK078 类"代码已完成但文档标未完成"能被自动发现。

.DESCRIPTION
    四层防御验收（对应 Check-TaskDocStatus.py 的 R0-R6）：
      1. 全仓真实扫描：141 份文档 0 FAIL（存量已迁移，棘轮闭合）
      2. 变异-反向滞后：把 TASK078 状态改成 proposed → R5 FAIL（TASK078 原病复现）
      3. 变异-虚标证据：把 PR#527 改成 PR#999999 → R2 FAIL
      4. 变异-内部矛盾：完成状态但表格有 ⏳ → R3 FAIL
      5. 变异-棘轮：改动的文档缺状态块 → R0 FAIL
      6. CI 门禁配置：ci.yml 的 task-doc-gate job 必须无条件（无 needs/if）

    变异用「备份原文件 → 改写 → 跑门禁 → finally 恢复」在真实仓库内进行，
    保证 git 历史（PR 证据链）完整。每个 case 用独立输出文件避免互相覆盖。
#>
[CmdletBinding()]
param([string]$Exe = "", [int]$TimeoutSec = 120)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$root = Get-AcceptanceRepoRoot
$gateScript = Join-Path $root "non_deliverables_tools/scripts/Check-TaskDocStatus.py"
$runDir = New-AcceptanceRunDir -Name "taskdoc-gate"
$target = Join-Path $root "docs/proposed/task/TASK078-启动性能优化-惰性加载引擎.md"
$backup = Join-Path $runDir "TASK078.original.md"
Copy-Item $target $backup -Force

function Invoke-Gate {
    param([string]$Scope = "all", [string]$Tag = "gate")
    $out = Join-Path $runDir "$Tag.out"
    $err = Join-Path $runDir "$Tag.err"
    if ($Scope -eq "all") {
        python3 $gateScript --scope all --repo $root >$out 2>$err
    } else {
        python3 $gateScript --scope changed --base WORKTREE --repo $root >$out 2>$err
    }
    $code = $LASTEXITCODE
    return @{ ExitCode = $code; Out = (Get-Content $out -Raw -Encoding utf8); Elapsed = 0 }
}

function Test-Rule {
    param([string]$CaseId, [string]$ExpectedRule, [hashtable]$Result)
    $hit = $Result.Out -match $ExpectedRule
    $ok = $Result.ExitCode -eq 1 -and $hit
    Write-CaseResult $CaseId $(if ($ok) { "PASS" } else { "FAIL" }) `
        ($Result.Elapsed ?? 0) "exit=$($Result.ExitCode),rule=$($ExpectedRule -replace '[^A-Z0-9-]','')"
}

function Reset-Target {
    Copy-Item $backup $target -Force
}

try {
    # CASE 1: 全仓真实扫描应 0 FAIL
    $r1 = Invoke-Gate -Scope all -Tag gate-full
    Write-CaseResult "TASKDOC-FULL-CLEAN" $(if ($r1.ExitCode -eq 0 -and $r1.Out -match "fail=0") { "PASS" } else { "FAIL" }) `
        0 "exit=$($r1.ExitCode)"

    # CASE 2: 反向滞后（TASK078 原病）
    Reset-Target
    $txt = (Get-Content $target -Raw -Encoding utf8).Replace("status: implemented", "status: proposed")
    $txt | Set-Content $target -Encoding utf8
    $r2 = Invoke-Gate -Scope all -Tag gate-stale
    Test-Rule -CaseId "TASKDOC-STALE-UNDONE" -ExpectedRule "R5-STALE-UNDONE" -Result $r2

    # CASE 3: 虚标证据
    Reset-Target
    $txt = (Get-Content $target -Raw -Encoding utf8).Replace("PR#527,PR#529", "PR#999999")
    $txt | Set-Content $target -Encoding utf8
    $r3 = Invoke-Gate -Scope all -Tag gate-fake
    Test-Rule -CaseId "TASKDOC-FAKE-EVIDENCE" -ExpectedRule "R2-EVIDENCE-FAKE" -Result $r3

    # CASE 4: 内部矛盾（完成状态 + 表格 ⏳）
    Reset-Target
    $txt = Get-Content $target -Raw -Encoding utf8
    $txt = $txt -replace '\| 3 \|[^\n]*\| ✅[^\n]*\|', '| 3 | 设计延迟接口 | ⏳ |'
    $txt | Set-Content $target -Encoding utf8
    $r4 = Invoke-Gate -Scope all -Tag gate-pending
    Test-Rule -CaseId "TASKDOC-PENDING-CONFLICT" -ExpectedRule "R3-PENDING-CONFLICT" -Result $r4

    # CASE 5: 棘轮（改动的文档缺状态块）— WORKTREE 模式读真实未提交改动
    Reset-Target
    $txt = Get-Content $target -Raw -Encoding utf8
    $txt -replace '(?s)<!-- TASK-STATUS.*?-->', '' | Set-Content $target -Encoding utf8
    $r5 = Invoke-Gate -Scope changed -Tag gate-noblock
    Test-Rule -CaseId "TASKDOC-RATCHET-BLOCK" -ExpectedRule "R0-BLOCK-MISSING" -Result $r5
}
finally {
    Reset-Target
}

# CASE 6: CI 门禁无条件（无 needs/if，纯文档 PR 也能跑）
$ci = Get-Content (Join-Path $root ".github/workflows/ci.yml") -Raw -Encoding utf8
$jobBlock = if ($ci -match '(?s)task-doc-gate:\s*(.*?)\n  detect:') { $Matches[1] } else { "" }
$unconditional = $jobBlock.Length -gt 0 -and $jobBlock -notmatch '(?m)^\s*(needs|if):'
Write-CaseResult "TASKDOC-CI-UNCONDITIONAL" $(if ($unconditional) { "PASS" } else { "FAIL" }) 0 "jobBlockFound=$($jobBlock.Length -gt 0)"

if ($script:AcceptanceFailures -gt 0) { exit 1 }
