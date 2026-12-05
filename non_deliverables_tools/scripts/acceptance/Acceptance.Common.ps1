#requires -Version 7.0
<#
.SYNOPSIS
    验收脚本公共函数 — 统一 CASE 输出、证据目录、外部 profile 构造。

.DESCRIPTION
    TASK170 P5 基座。所有 Test-*.ps1 点源本文件，保证：
      1. 每个 case 输出一行机读结果：CASE <id> PASS|FAIL|SKIP <ms> <evidence>
      2. 证据统一写 .xxx/logs/acceptance/<yyyyMMdd-HHmmss>/<case>/
      3. 外部 profile 以 UTF-8(无 BOM) 落盘，避免 JCC_PROFILE_DIR 解析异常
#>

$script:AcceptanceRepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
$script:AcceptanceProbe = Join-Path $PSScriptRoot "Invoke-ExeProbe.ps1"
$script:AcceptanceFailures = 0

function Get-AcceptanceRepoRoot { return $script:AcceptanceRepoRoot }

<#
.SYNOPSIS
    构建新鲜度守卫 — exe 必须比 native_tui 源码新，否则这一轮验收证明的是旧二进制。

.DESCRIPTION
    TASK180 的教训：拿 `bin/jcc.d/dev`（12-04 构建）去和 claude 对比，把"详情页没有分区底色 /
    详细模式丢 diff 着色"当成了产品缺陷，实际是那次构建早于分区着色提交（12-05 22:21）。
    验收结论一旦建立在旧二进制上，后面所有"修复"都在治不存在的病。
    这里用「exe 写时间 ≥ 源码最新写时间」做代理判据（增量构建下两者同源），
    过旧直接抛错（fail fast），而不是让脚本跑出一堆假红/假绿。
#>
function Assert-ExeFresh {
    param(
        [Parameter(Mandatory)][string]$Exe,
        [string]$SourceRoot
    )

    if (-not (Test-Path $Exe)) { throw "找不到 exe：$Exe" }
    if (-not $SourceRoot) { $SourceRoot = Join-Path $script:AcceptanceRepoRoot "native_tui/src" }
    if (-not (Test-Path $SourceRoot)) { return }

    # 判据取**构建产物目录里最新的 dll/exe**，不是 jcc.exe 本身：apphost 只在首次构建时写，
    # 之后改代码只更新 NativeTui.Core.dll —— 拿 apphost 时间当基准会把"刚构建完"判成过期
    # （本轮就误伤过一次）。反过来，运行时诊断文件（transcript-*.txt / *.trace）落在同目录，
    # 也不能算进产物时间，故按扩展名白名单取。
    $installDir = Split-Path -Parent $Exe
    $newestOut = Get-ChildItem $installDir -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -in '.dll', '.exe' } |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if ($null -eq $newestOut) { $newestOut = Get-Item $Exe }
    $exeTime = $newestOut.LastWriteTimeUtc
    $newest = Get-ChildItem $SourceRoot -Recurse -File -Include *.cs, *.csproj -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if ($null -eq $newest) { return }
    if ($newest.LastWriteTimeUtc -le $exeTime) { return }

    $delta = [math]::Round(($newest.LastWriteTimeUtc - $exeTime).TotalMinutes, 1)
    throw ("构建产物早于源码 {0} 分钟，拒绝在旧二进制上验收：{1}（产物 {2} / 源码 {3}）— 先跑 build/build.ps1 -Fast" -f
        $delta, $Exe, $newestOut.Name, $newest.FullName)
}

function New-AcceptanceRunDir {
    param([string]$RunId = (Get-Date -Format "yyyyMMdd-HHmmss"))
    $dir = Join-Path $script:AcceptanceRepoRoot ".xxx/logs/acceptance/$RunId"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    return $dir
}

function New-CaseEvidenceDir {
    param([Parameter(Mandatory)][string]$CaseId, [string]$Root)
    if (-not $Root) { $Root = New-AcceptanceRunDir }
    $dir = Join-Path $Root $CaseId
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    return $dir
}

<#
.SYNOPSIS 输出并记账一行 CASE 结果。
.PARAMETER Status PASS|FAIL|SKIP
#>
function Write-CaseResult {
    param(
        [Parameter(Mandatory)][string]$CaseId,
        [Parameter(Mandatory)][ValidateSet("PASS", "FAIL", "SKIP")][string]$Status,
        [Parameter(Mandatory)][long]$DurationMs,
        [string]$Evidence = "",
        [string]$Detail = ""
    )
    $line = "CASE {0} {1} {2} {3}" -f $CaseId, $Status, $DurationMs, $Evidence
    if ($Detail) { $line += " | $Detail" }
    Write-Output $line
    if ($Status -eq "FAIL") { $script:AcceptanceFailures++ }
}

function Get-AcceptanceFailures { return $script:AcceptanceFailures }

<#
.SYNOPSIS 调用 Invoke-ExeProbe（-PassThru），返回探针结果对象。
#>
function Invoke-AcceptanceProbe {
    param(
        [Parameter(Mandatory)][string]$Exe,
        [string[]]$Arguments = @("--version"),
        [hashtable]$Environment = @{},
        [int]$TimeoutSec = 60,
        [int[]]$ExpectedExitCodes = @(0),
        [string]$Name = "probe"
    )
    return (& $script:AcceptanceProbe -Exe $Exe -Arguments $Arguments -Environment $Environment `
            -TimeoutSec $TimeoutSec -ExpectedExitCodes $ExpectedExitCodes -Name $Name -PassThru)
}

<#
.SYNOPSIS 读取探针捕获的 stdout（UTF-8）。
#>
function Get-ProbeStdOut {
    param([Parameter(Mandatory)]$Probe)
    if (-not (Test-Path $Probe.stdoutPath)) { return "" }
    return (Get-Content $Probe.stdoutPath -Raw -Encoding utf8)
}

function Get-ProbeStdErr {
    param([Parameter(Mandatory)]$Probe)
    if (-not (Test-Path $Probe.stderrPath)) { return "" }
    return (Get-Content $Probe.stderrPath -Raw -Encoding utf8)
}

<#
.SYNOPSIS 写一个外部 profile 文件（UTF-8 无 BOM，LF 换行）。
#>
function New-ExternalProfileFile {
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Yaml
    )
    New-Item -ItemType Directory -Force -Path $Directory | Out-Null
    $path = Join-Path $Directory "$Name.yaml"
    [System.IO.File]::WriteAllText($path, $Yaml, [System.Text.UTF8Encoding]::new($false))
    return $path
}

<#
.SYNOPSIS 判断文本是否包含指定字面量（大小写不敏感）。
#>
function Test-TextContains {
    param([string]$Text, [Parameter(Mandatory)][string]$Needle)
    if ($null -eq $Text) { return $false }
    return $Text.IndexOf($Needle, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
}
