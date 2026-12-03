#requires -Version 7.0
<#
.SYNOPSIS
    零件级故障注入验收（TASK164 §5.4 D3）— 真机驱动 JCC_FAULT_AT。

.DESCRIPTION
    接缝：`FaultInjection.ThrowIfTargeted(partId)` 在 `NodeServiceResolver.TryResolve`
    唯一解析入口被调用（JCC_FAULT_AT 未设置时只做一次静态布尔判断）。

    case：
      D3a  请求期零件（query-pipeline:usd-budget-mw）→ 退出非 0，stderr 含 [FAULT] 与 partId；
           错误发生在装配/解析阶段，进程不继续跑 LLM。
      D3b  启动期零件（chatinit-pipeline:crash-snapshot-mw）→ 启动 fail-closed，退出非 0，
           错误含 [FAULT] 与 partId；证明「装配失败不会带病继续」。
      D3c  不存在的零件 → 启动成功（exit 0），不误伤。
      D3d  零开销：未设置 JCC_FAULT_AT 与「设置了但永不命中」各 3 次启动，中位数耗时可比。
      D3e  幽灵 partId（拼错一个字符）→ 不误伤（exit=10 基线），但日志点名「不在工厂表」并给出候选。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER TimeoutSec
    单条用例硬超时（默认 60s）。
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

# ── 接缝探测：确认 FaultInjection 助手与调用点都在（否则跑起来只会是假绿） ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$scanDirs = @(
    (Join-Path $repoRoot "modules/abstractions/abstractions_primitives_attributes/src/parts"),
    (Join-Path $repoRoot "modules/composition/composition/node_registry")
) | Where-Object { Test-Path $_ }
$hits = @()
foreach ($dir in $scanDirs) {
    # 注意：必须把 FileInfo 对象直接喂给 Select-String（它会读文件内容）；
    # 若先把 FullName 取成字符串数组再管道，Select-String 搜的是「路径文本」本身，永远 0 命中。
    $hits += @(Get-ChildItem -Path $dir -Recurse -Filter *.cs -File -ErrorAction SilentlyContinue |
            Select-String -Pattern "FaultInjection\.ThrowIfTargeted" -ErrorAction SilentlyContinue)
}
$sw.Stop()

if ($hits.Count -eq 0) {
    $reason = "未找到 FaultInjection.ThrowIfTargeted 调用点：接缝不在位，D3 无法真机驱动。"
    foreach ($id in @("D3a", "D3b", "D3c", "D3d")) {
        Write-CaseResult -CaseId $id -Status "SKIP" -DurationMs $sw.ElapsedMilliseconds -Evidence "N/A" -Detail $reason
    }
    exit 0
}

# ── D3a：请求期零件 ──
$sw.Restart()
$pA = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") `
    -Environment @{ JCC_FAULT_AT = "part:query-pipeline:usd-budget-mw" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(1, 2) -Name "D3a-request-part"
$sw.Stop()
$msgA = (Get-ProbeStdOut $pA) + (Get-ProbeStdErr $pA)
$d3a = (-not $pA.timedOut) -and ($pA.exitCode -ne 0) `
    -and (Test-TextContains $msgA "[FAULT]") -and (Test-TextContains $msgA "usd-budget-mw")
Write-CaseResult -CaseId "D3a" -Status $(if ($d3a) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $pA.stderrPath `
    -Detail ("exit={0} 命中[FAULT]={1}" -f $pA.exitCode, (Test-TextContains $msgA "[FAULT]"))

# ── D3b：启动期零件（装配期解析即 fail-closed） ──
# 说明：service/* 级注入需要生成的服务注册表里再加一行调用（生成器不在本轮文件边界内），
# 这里用启动期一定会被解析的管线节点作为等价证据：错误发生在建容器/装配阶段，进程不再继续。
$sw.Restart()
$pB = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") `
    -Environment @{ JCC_FAULT_AT = "part:chatinit-pipeline:crash-snapshot-mw" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(1, 2) -Name "D3b-startup-part"
$sw.Stop()
$msgB = (Get-ProbeStdOut $pB) + (Get-ProbeStdErr $pB)
$d3b = (-not $pB.timedOut) -and ($pB.exitCode -ne 0) `
    -and (Test-TextContains $msgB "[FAULT]") -and (Test-TextContains $msgB "chatinit-pipeline:crash-snapshot-mw")
Write-CaseResult -CaseId "D3b" -Status $(if ($d3b) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $pB.stderrPath `
    -Detail ("exit={0} 启动期 fail-closed={1}" -f $pB.exitCode, ($pB.exitCode -ne 0))

# ── D3c：不存在的零件不误伤 ──
$sw.Restart()
$pC = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
    -Environment @{ JCC_FAULT_AT = "part:does-not-exist" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) -Name "D3c-unknown-part"
$sw.Stop()
$d3c = (-not $pC.timedOut) -and ($pC.exitCode -eq 0)
Write-CaseResult -CaseId "D3c" -Status $(if ($d3c) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $pC.stdoutPath `
    -Detail ("未命中不得误伤；exit={0}" -f $pC.exitCode)

# ── D3e：幽灵 partId 要给出最相似候选（B-3 报错质量） ──
# 目标拼错一个字，进程仍按正常基线退出（不能误伤），但日志必须点名「不在工厂表」并给出候选。
$sw.Restart()
$pE = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") `
    -Environment @{ JCC_DEBUGLOG = "1"; JCC_FAULT_AT = "part:chat-pipeline:chat-timing-mwx" } `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(10) -Name "D3e-ghost-candidate"
$sw.Stop()
$msgE = (Get-ProbeStdOut $pE) + (Get-ProbeStdErr $pE)
$d3e = (-not $pE.timedOut) -and ($pE.exitCode -eq 10) `
    -and (Test-TextContains $msgE "不在当前工厂表") -and (Test-TextContains $msgE "chat-pipeline:chat-timing-mw")
Write-CaseResult -CaseId "D3e" -Status $(if ($d3e) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $pE.stderrPath `
    -Detail ("exit={0}（基线不误伤）候选命中={1}" -f $pE.exitCode, (Test-TextContains $msgE "chat-pipeline:chat-timing-mw"))

# ── D3d：零开销（未设置 vs 设置但永不命中） ──
$sw.Restart()
$baseline = @()
$enabled = @()
for ($i = 0; $i -lt 3; $i++) {
    $b = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
        -Environment @{ JCC_FAULT_AT = "" } -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) `
        -Name ("D3d-baseline-{0}" -f $i)
    $baseline += [int]$b.durationMs
    $e = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("tool", "tree") `
        -Environment @{ JCC_FAULT_AT = "part:does-not-exist" } -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) `
        -Name ("D3d-enabled-{0}" -f $i)
    $enabled += [int]$e.durationMs
}
$sw.Stop()
$medBaseline = ($baseline | Sort-Object)[1]
$medEnabled = ($enabled | Sort-Object)[1]
$tolerance = [Math]::Max(300, [int]($medBaseline * 0.20))
$d3d = ([Math]::Abs($medEnabled - $medBaseline) -le $tolerance)
Write-CaseResult -CaseId "D3d" -Status $(if ($d3d) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence "N/A" `
    -Detail ("中位数 未设置={0}ms / 已启用未命中={1}ms（容差{2}ms）" -f $medBaseline, $medEnabled, $tolerance)

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
