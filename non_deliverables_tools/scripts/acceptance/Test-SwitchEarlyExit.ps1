#requires -Version 7.0
<#
.SYNOPSIS
    开关早退攻击（TASK164 §5.2 B1–B5）— 通过外部 profile 目录改变组合，验证早退/冲突/幽灵节点。

.DESCRIPTION
    B1/B2/B3 为「组合裁剪」：外部 profile 继承 base 并 excludes 目标节点/能力，
    以 --dump-profile 断言解析结果（基线 base 必须包含同一节点，证明裁剪生效而非本来就没有）。
    B4/B5 为「错误早暴露」：幽灵节点与互斥重复必须让 --dump-nodes --verify 非 0 退出且错误含目标键。
    B1 额外做一次真实启动（JCC_PROFILE_DIR + --profile），验证加载外部分片不崩、不卡死。

    LLM 请求计数需要可用的 Mock 供应商（本机被 hub 托管覆盖，见 TASK170 §7 未覆盖路径），
    因此 B1 的「请求计数=0」在脚本内以「启动不落 LLM 之前的失败」替代记录，不伪报 PASS。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER TimeoutSec
    单次探针硬超时。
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
$runDir = New-AcceptanceRunDir
$profileRoot = Join-Path $repoRoot ".xxx/acceptance/profiles"
New-Item -ItemType Directory -Force -Path $profileRoot | Out-Null

function Invoke-DumpProfile {
    param([string]$Directory, [string]$ProfileName, [string]$CaseId)
    $env = @{}
    if ($Directory) { $env["JCC_PROFILE_DIR"] = $Directory }
    return Invoke-AcceptanceProbe -Exe $Exe -Arguments @("--dump-profile", $ProfileName) `
        -Environment $env -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0) -Name $CaseId
}

function Test-NodeAbsent {
    param([string]$Text, [string]$NodeId, [string]$Consumer)
    # dump-profile 每行形如 "  - <id> (priority=N)"；用行首锚定避免被其他消费点同名项干扰。
    $pattern = "(?m)^\s+-\s+" + [regex]::Escape($NodeId) + "\s+\(priority="
    if (-not $Consumer) { return -not ($Text -match $pattern) }
    $consumerPattern = '(?ms)^消费点: ' + [regex]::Escape($Consumer) + '\s*$(.*?)(?=^消费点: |\z)'
    $section = [regex]::Match($Text, $consumerPattern)
    if (-not $section.Success) { return $false }
    return -not ($section.Groups[1].Value -match $pattern)
}

# ── 基线：base 必须包含将被裁掉的节点，否则后续断言无意义 ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$baseDump = Invoke-DumpProfile -Directory "" -ProfileName "base" -CaseId "B0-baseline-base"
$baseText = Get-ProbeStdOut $baseDump
$baselineOk = ($baseDump.exitCode -eq 0) -and
              (Test-TextContains $baseText "stream-crash-snapshot-mw") -and
              (Test-TextContains $baseText "save-context-mw") -and
              (Test-TextContains $baseText "dream")
$sw.Stop()
Write-CaseResult -CaseId "B0" -Status $(if ($baselineOk) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $baseDump.stdoutPath `
    -Detail $(if ($baselineOk) { "base 含三个待裁剪目标" } else { "base 基线缺失，后续 case 不可信" })
if (-not $baselineOk) {
    exit 1
}

# ── B1：关掉 chat-pipeline 首节点 ──
$sw.Restart()
$dirB1 = Join-Path $profileRoot "b1"
$null = New-ExternalProfileFile -Directory $dirB1 -Name "base-b1" -Yaml @"
inherits: base
excludes:
  - chat-pipeline:stream-crash-snapshot-mw
"@
$probeB1 = Invoke-DumpProfile -Directory $dirB1 -ProfileName "base-b1" -CaseId "B1-dump"
$textB1 = Get-ProbeStdOut $probeB1
$b1Pass = ($probeB1.exitCode -eq 0) -and (Test-NodeAbsent $textB1 "stream-crash-snapshot-mw" "chat-pipeline") -and
          (Test-TextContains $textB1 "stream-rate-limit-mw")
$sw.Stop()
Write-CaseResult -CaseId "B1" -Status $(if ($b1Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $probeB1.stdoutPath `
    -Detail "外部 profile 裁掉首节点，其余节点保留"

# ── B1-startup：真实启动加载外部 profile（不崩不卡） ──
$sw.Restart()
$startupB1 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("--profile", "base-b1", "-p", "hi") `
    -Environment @{ JCC_PROFILE_DIR = $dirB1 } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(0, 10) -Name "B1-startup"
$errB1 = Get-ProbeStdErr $startupB1
$startupB1Pass = (-not $startupB1.timedOut) -and
                 (-not (Test-TextContains $errB1 "[PROFILE-DIR-")) -and
                 (-not (Test-TextContains $errB1 "Circular inheritance"))
$sw.Stop()
Write-CaseResult -CaseId "B1-startup" -Status $(if ($startupB1Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $startupB1.stderrPath `
    -Detail ("exit={0}（0/10 均可接受：本机 LLM 走 hub 且无凭据）" -f $startupB1.exitCode)

# ── B2：关掉 chat-pipeline 末节点 ──
$sw.Restart()
$dirB2 = Join-Path $profileRoot "b2"
$null = New-ExternalProfileFile -Directory $dirB2 -Name "base-b2" -Yaml @"
inherits: base
excludes:
  - chat-pipeline:save-context-mw
"@
$probeB2 = Invoke-DumpProfile -Directory $dirB2 -ProfileName "base-b2" -CaseId "B2-dump"
$textB2 = Get-ProbeStdOut $probeB2
$b2Pass = ($probeB2.exitCode -eq 0) -and (Test-NodeAbsent $textB2 "save-context-mw" "chat-pipeline") -and
          (Test-TextContains $textB2 "cleanup-injections-mw")
$sw.Stop()
Write-CaseResult -CaseId "B2" -Status $(if ($b2Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $probeB2.stdoutPath `
    -Detail "末节点被裁，前序节点仍在（落盘缺失由运行时承担，本机无 LLM 不可验证）"

# ── B3：能力关闭（capabilities:dream） ──
$sw.Restart()
$dirB3 = Join-Path $profileRoot "b3"
$null = New-ExternalProfileFile -Directory $dirB3 -Name "base-b3" -Yaml @"
inherits: base
excludes:
  - capabilities:dream
"@
$probeB3 = Invoke-DumpProfile -Directory $dirB3 -ProfileName "base-b3" -CaseId "B3-dump"
$textB3 = Get-ProbeStdOut $probeB3
$b3Pass = ($probeB3.exitCode -eq 0) -and (Test-NodeAbsent $textB3 "dream" "capabilities") -and
          (Test-TextContains $textB3 "code-index")
$sw.Stop()
Write-CaseResult -CaseId "B3" -Status $(if ($b3Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $probeB3.stdoutPath `
    -Detail "能力节点可裁剪，其余能力保留"

# ── B4：幽灵节点必须启动失败 ──
$sw.Restart()
$dirB4 = Join-Path $profileRoot "b4"
$null = New-ExternalProfileFile -Directory $dirB4 -Name "base-b4" -Yaml @"
inherits: base
includes:
  chat-pipeline:
    nodes:
      - id: ghost-node-mw
        priority: 999
"@
$probeB4 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("--dump-nodes", "--verify", "--json") `
    -Environment @{ JCC_PROFILE_DIR = $dirB4 } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(1) -Name "B4-verify"
$textB4 = Get-ProbeStdOut $probeB4
$b4Pass = ($probeB4.exitCode -eq 1) -and (Test-TextContains $textB4 "chat-pipeline:ghost-node-mw")
$sw.Stop()
Write-CaseResult -CaseId "B4" -Status $(if ($b4Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $probeB4.stdoutPath `
    -Detail ("宣告无工厂的节点必须让 verify 失败；exit={0}" -f $probeB4.exitCode)

# ── B5：互斥消费点内重复 provider 必须失败 ──
# 注意：includes 合并按 id 去重（后写覆盖），无法造出重复；必须整体替换 base 分片才能表达「同键两条」。
$sw.Restart()
$dirB5 = Join-Path $profileRoot "b5"
$null = New-ExternalProfileFile -Directory $dirB5 -Name "base" -Yaml @"
consumers:
  llm-providers:
    contract: provider
    nodes:
      - id: anthropic
        priority: 900
      - id: anthropic
        priority: 800
"@
$probeB5 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("--dump-nodes", "--verify", "--json") `
    -Environment @{ JCC_PROFILE_DIR = $dirB5 } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(1) -Name "B5-verify"
$textB5 = (Get-ProbeStdOut $probeB5) + (Get-ProbeStdErr $probeB5)
# 现状：resolve 阶段 ToDictionary 直接抛「同键重复」，错误里带节点 id（anthropic）但不带消费点名。
$b5Pass = ($probeB5.exitCode -eq 1) -and (Test-TextContains $textB5 "anthropic") -and
          ((Test-TextContains $textB5 "same key") -or (Test-TextContains $textB5 "重复"))
$sw.Stop()
Write-CaseResult -CaseId "B5" -Status $(if ($b5Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $probeB5.stderrPath `
    -Detail ("互斥重复必须 fail-closed；exit={0}" -f $probeB5.exitCode)

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
