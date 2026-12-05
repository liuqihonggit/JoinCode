#requires -Version 7.0
<#
.SYNOPSIS
    P4 能力与插件清单 YAML 化的真机验收（TASK169）。

.DESCRIPTION
    验的是「装配数据真的来自 YAML」而不是「代码里又写了一遍」：
      1. 默认 profile：清单加载打点 + 6 插件全部 loaded（与改动前行为一致）
      2. 外部 profile 关 dream / code-index / todo：插件不加载、上下文服务为 null
      3. 资源错误（JCC_CAPABILITIES_DIR / JCC_PLUGINS_FILE 指向不存在）：fail-closed
      4. 幽灵插件：required=true → 启动失败；required=false → 降级并打 missing
      5. load: ondemand → 不主动加载
    每个 case 都经 Invoke-ExeProbe（硬超时 + 退出码断言），禁止裸起进程。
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
$extDir = Join-Path $runDir "external"
New-Item -ItemType Directory -Force -Path $extDir | Out-Null

function Invoke-CapabilityCase {
    param(
        [Parameter(Mandatory)][string]$CaseId,
        [string[]]$Arguments = @('-p', 'hi'),
        [hashtable]$Environment = @{},
        [int[]]$ExpectedExitCodes = @(10),
        [string[]]$Needles = @(),
        [string[]]$Absent = @(),
        [switch]$AllowDtotPrecheckShortCircuit
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $probeArgs = @{
        Exe = $Exe
        Arguments = $Arguments
        Environment = $Environment
        TimeoutSec = $TimeoutSec
        ExpectedExitCodes = $ExpectedExitCodes
        Name = $CaseId.ToLowerInvariant()
    }
    # D-ToT 前置检查是确定性的短路路径：命中「已有实现痕迹」时不会调用模型，
    # 退出码 0 与「无凭据 exit=10」等价。仅对显式声明该语义的 case 放宽。
    if ($AllowDtotPrecheckShortCircuit) {
        $probeArgs.ExpectedExitCodes = @(0) + $ExpectedExitCodes
    }
    $probe = Invoke-AcceptanceProbe @probeArgs
    $sw.Stop()
    $text = (Get-ProbeStdOut $probe) + "`n" + (Get-ProbeStdErr $probe)
    $ok = [bool]$probe.pass
    $detail = "exit=$($probe.exitCode) expect=$($probe.expected)"
    $hasPrecheckEvidence = $text.IndexOf('[D-ToT 前置检查]', [System.StringComparison]::OrdinalIgnoreCase) -ge 0
    if ($AllowDtotPrecheckShortCircuit -and $probe.exitCode -eq 0 -and -not $hasPrecheckEvidence) {
        # exit=0 只允许来自 D-ToT 前置检查的确定性短路；否则就是意外成功，按失败处理。
        $ok = $false
        $detail += '; exit=0 但缺少 [D-ToT 前置检查] 证据'
    }
    foreach ($needle in $Needles) {
        if ($text.IndexOf($needle, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
            $ok = $false
            $detail += "; 缺: $needle"
        }
    }
    foreach ($forbidden in $Absent) {
        if ($text.IndexOf($forbidden, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $ok = $false
            $detail += "; 不应出现: $forbidden"
        }
    }
    Write-CaseResult -CaseId $CaseId -Status $(if ($ok) { 'PASS' } else { 'FAIL' }) `
        -DurationMs $sw.ElapsedMilliseconds -Evidence $probe.stdoutPath -Detail $detail
}

function New-GatedProfile {
    param([string]$Name, [string]$Capability)
    $yaml = @"
name: $Name
inherits: base
excludes:
  - capabilities:$Capability
"@
    return New-ExternalProfileFile -Directory $extDir -Name $Name -Yaml $yaml
}

$debug = @{ JCC_DEBUGLOG = '1' }

# ── 1. 默认 profile 对账 ──
Invoke-CapabilityCase -CaseId 'P4-CAPS-DEFAULT' -Environment $debug -AllowDtotPrecheckShortCircuit `
    -Needles @('[CAPS-MANIFEST] capabilities=7', '[CAPS-MANIFEST] plugins=6',
               '[CAPS-PLUGIN] dream=loaded', '[CAPS-PLUGIN] code-index=loaded',
               '[CAPS] todo=on')

# ── 2. 能力关闭 → 插件不加载 / 上下文字段为 null ──
New-GatedProfile -Name 'p4-nodream' -Capability 'dream' | Out-Null
$noDream = @{ JCC_DEBUGLOG = '1'; JCC_PROFILE_DIR = $extDir }
Invoke-CapabilityCase -CaseId 'P4-CAPS-NO-DREAM' -Arguments @('--profile', 'p4-nodream', '-p', 'hi') `
    -Environment $noDream -Needles @('[CAPS-PLUGIN] dream=skip gate=dream') -Absent @('dream=loaded')

New-GatedProfile -Name 'p4-nocodeindex' -Capability 'code-index' | Out-Null
Invoke-CapabilityCase -CaseId 'P4-CAPS-NO-CODEINDEX' -Arguments @('--profile', 'p4-nocodeindex', '-p', 'hi') `
    -Environment $noDream -Needles @('[CAPS-PLUGIN] code-index=skip gate=code-index') -Absent @('code-index=loaded')

New-GatedProfile -Name 'p4-notodo' -Capability 'todo' | Out-Null
Invoke-CapabilityCase -CaseId 'P4-CAPS-NO-TODO' -Arguments @('--profile', 'p4-notodo', '-p', 'hi') `
    -Environment $noDream -Needles @('[CAPS] todo=off', 'todo=null')

# ── 3. 资源错误 fail-closed ──
Invoke-CapabilityCase -CaseId 'P4-RES-CAPS-MISSING' -ExpectedExitCodes @(1) `
    -Environment @{ JCC_CAPABILITIES_DIR = (Join-Path $extDir 'no-such-dir') } `
    -Needles @('[COMPOSE-RESOURCE]')

Invoke-CapabilityCase -CaseId 'P4-RES-PLUGINS-MISSING' -ExpectedExitCodes @(1) `
    -Environment @{ JCC_PLUGINS_FILE = (Join-Path $extDir 'no-such-plugins.yaml') } `
    -Needles @('[COMPOSE-RESOURCE]')

# ── 4. 外部能力清单非法（重复 id）→ fail-closed ──
$badCapsDir = Join-Path $extDir 'bad-caps'
$badCaps = @"
schema: 1
capabilities:
  - id: todo
    summary: a
    services: []
    context: []
  - id: todo
    summary: b
    services: []
    context: []
"@
[System.IO.File]::WriteAllText((Join-Path (New-Item -ItemType Directory -Force -Path $badCapsDir).FullName 'capabilities.yaml'),
    $badCaps, [System.Text.UTF8Encoding]::new($false))
Invoke-CapabilityCase -CaseId 'P4-CAPS-DUP-ID' -ExpectedExitCodes @(1) `
    -Environment @{ JCC_CAPABILITIES_DIR = $badCapsDir } -Needles @('重复声明')

# ── 5. 幽灵插件：required 失败 / 可选降级 ──
$basePlugins = Get-Content (Join-Path $repoRoot 'resources/composition/plugins.yaml') -Raw -Encoding utf8
$ghostRequired = $basePlugins.TrimEnd() + "`n  - id: ghost`n    type: Not.Exists.GhostPlugin`n    required: true`n    load: background`n"
$ghostRequiredPath = Join-Path $extDir 'plugins-ghost-required.yaml'
[System.IO.File]::WriteAllText($ghostRequiredPath, $ghostRequired, [System.Text.UTF8Encoding]::new($false))
Invoke-CapabilityCase -CaseId 'P4-GHOST-REQUIRED' -ExpectedExitCodes @(1) `
    -Environment @{ JCC_DEBUGLOG = '1'; JCC_PLUGINS_FILE = $ghostRequiredPath } `
    -Needles @('[COMPOSE]', 'ghost')

$ghostOptional = $basePlugins.TrimEnd() + "`n  - id: ghost`n    type: Not.Exists.GhostPlugin`n    required: false`n    load: background`n"
$ghostOptionalPath = Join-Path $extDir 'plugins-ghost-optional.yaml'
[System.IO.File]::WriteAllText($ghostOptionalPath, $ghostOptional, [System.Text.UTF8Encoding]::new($false))
Invoke-CapabilityCase -CaseId 'P4-GHOST-OPTIONAL' `
    -Environment @{ JCC_DEBUGLOG = '1'; JCC_PLUGINS_FILE = $ghostOptionalPath } `
    -Needles @('[CAPS-PLUGIN] ghost=missing')

# ── 6. load: ondemand 不主动加载 ──
$onDemand = @"
schema: 1
plugins:
  - id: telemetry
    type: Core.Telemetry.TelemetryPlugin
    required: true
    load: background
  - id: agent-roles
    type: Core.Agents.AgentRolesPlugin
    required: true
    load: background
  - id: llm-providers
    type: JoinCode.Llm.Plugins.LlmProvidersPlugin
    required: true
    load: background
  - id: mcp-init
    type: JoinCode.Mcp.Plugins.McpInitPlugin
    required: true
    load: background
  - id: dream
    type: JoinCode.Dream.DreamPlugin
    capability: dream
    required: false
    load: ondemand
  - id: code-index
    type: JoinCode.CodeIndex.CSharpLanguagePlugin
    capability: code-index
    required: false
    load: background
"@
$onDemandPath = Join-Path $extDir 'plugins-ondemand.yaml'
[System.IO.File]::WriteAllText($onDemandPath, $onDemand, [System.Text.UTF8Encoding]::new($false))
Invoke-CapabilityCase -CaseId 'P4-PLUGIN-ONDEMAND' `
    -Environment @{ JCC_DEBUGLOG = '1'; JCC_PLUGINS_FILE = $onDemandPath } `
    -Needles @('dream=ondemand') -Absent @('dream=loaded')
