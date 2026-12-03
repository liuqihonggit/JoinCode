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
