#requires -Version 7.0
<#
.SYNOPSIS
    验证 Measure-TestStartup.py 两种调用模式（fastrunner / 裸参数）与错误路径。

.DESCRIPTION
    背景：ADR0132「AOT 启动收益待 CI 补测」要求测 jcc.exe --version 的冷启动耗时，
    而原脚本硬编码 exe + `--case <case>`（fastrunner 专用）。新增 --raw-args 模式
    后必须证明：(1) 新模式能测任意 CLI 参数；(2) 旧 fastrunner 模式参数构造未变；
    (3) 两种模式混淆时明确报错而非静默跑错。

    用系统 python3 + 一个 bash 假 exe（按 argv 回显并 exit 0），不依赖 .NET/网络。

    每个 case 输出一行：CASE <id> PASS|FAIL|SKIP <ms> <evidence>
#>

param(
    [string]$Exe = "",
    [int]$TimeoutSec = 60
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
$measureScript = Join-Path $repoRoot "non_deliverables_tools/scripts/Measure-TestStartup.py"
$runDir = New-AcceptanceRunDir "startup-measure-modes"

if (-not (Test-Path $measureScript)) { throw "找不到 Measure-TestStartup.py: $measureScript" }

# 假 exe：把收到的 argv 全部回显，exit 0。
# 这样我们能从 --json 输出的 case 字段 + 脚本是否成功，反推 argv 构造是否正确。
# Windows 原生 Python 的 subprocess 无法执行 bash shebang 脚本（WinError 193），
# 所以按 OS 选格式：Windows 用 .bat，Linux 用 bash 脚本。
$fakeBin = Join-Path $runDir "fakebin"
New-Item -ItemType Directory -Force -Path $fakeBin | Out-Null
if ($IsWindows) {
    $fakeExe = Join-Path $fakeBin "fake-exe.bat"
    @'
@echo off
echo ARGV: %*
exit /b 0
'@ | Set-Content -Path $fakeExe -Encoding ascii
} else {
    $fakeExe = Join-Path $fakeBin "fake-exe"
    @'
#!/usr/bin/env bash
printf 'ARGV:'
for a in "$@"; do printf ' <%s>' "$a"; done
printf '\n'
exit 0
'@ | Set-Content -Path $fakeExe -Encoding utf8
    chmod +x $fakeExe
}

function Write-CaseResult {
    param([string]$Id, [bool]$Pass, [int]$Ms, [string]$Evidence)
    $status = if ($Pass) { "PASS" } else { "FAIL" }
    Write-Output ("CASE {0} {1} {2} {3}" -f $Id, $status, $Ms, $Evidence)
    if (-not $Pass) { $script:AcceptanceFailures++ }
}

function Invoke-Measure {
    param([string[]]$PythonArgs)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $outFile = Join-Path $runDir "measure.out"
    $errFile = Join-Path $runDir "measure.err"
    try {
        $output = & python3 $measureScript @PythonArgs 2>$errFile
        $exitCode = $LASTEXITCODE
    } catch {
        $output = ""
        $exitCode = 99
    }
    $sw.Stop()
    return [pscustomobject]@{
        ExitCode = $exitCode
        Out      = ($output -join "`n")
        Err      = (Get-Content $errFile -Raw -Encoding utf8)
        Elapsed  = [int]$sw.ElapsedMilliseconds
    }
}

# 场景 1：裸参数模式 —— --raw-args 后的参数原样传给 exe，不注入 --case。
$r1 = Invoke-Measure @("--exe", $fakeExe, "--suite", "raw_smoke", "--runs", "3",
                       "--json", "--raw-args", "--version")
$rawOk = $r1.ExitCode -eq 0 -and $r1.Out -match '"mode": "raw-args"' -and $r1.Out -match 'p95_ms'
Write-CaseResult "MEASURE-RAW-ARGS" $rawOk $r1.Elapsed "exit=$($r1.ExitCode)"

# 场景 2：fastrunner 模式（回归）—— 仍传 --exe + --case，构造 argv 含 --case <case>。
$r2 = Invoke-Measure @("--exe", $fakeExe, "--case", "FakeTests.Pass", "--suite", "fast_smoke",
                       "--runs", "3", "--json")
$fastOk = $r2.ExitCode -eq 0 -and $r2.Out -match '"mode": "fastrunner"' -and $r2.Out -match '"case": "FakeTests.Pass"'
Write-CaseResult "MEASURE-FASTRUNNER-MODE" $fastOk $r2.Elapsed "exit=$($r2.ExitCode)"

# 场景 3：两种模式混淆 —— fastrunner 模式缺 --case 必须明确报错 exit 2，不静默跑。
$r3 = Invoke-Measure @("--exe", $fakeExe, "--runs", "2")
$errOk = $r3.ExitCode -eq 2 -and $r3.Err -match "--case|--raw-args"
Write-CaseResult "MEASURE-MISSING-CASE" $errOk $r3.Elapsed "exit=$($r3.ExitCode)"

# 场景 4：裸参数模式允许多参数（如 jcc gh pr view 882）—— 全部原样传递。
$r4 = Invoke-Measure @("--exe", $fakeExe, "--suite", "raw_multi", "--runs", "2",
                       "--json", "--raw-args", "gh", "pr", "view", "882", "--json")
$multiOk = $r4.ExitCode -eq 0 -and $r4.Out -match '"mode": "raw-args"'
Write-CaseResult "MEASURE-RAW-MULTI" $multiOk $r4.Elapsed "exit=$($r4.ExitCode)"

if ($script:AcceptanceFailures -gt 0) { exit 1 }
