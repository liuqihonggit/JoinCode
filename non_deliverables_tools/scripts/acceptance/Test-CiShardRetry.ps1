#requires -Version 7.0
<#
.SYNOPSIS
    验证 ci-test-shards.sh 的 flaky 受控重试语义（三种场景）。

.DESCRIPTION
    背景：PR #882 的 CI 出现 Host.Tests 1/1490 偶发失败，本地无法复现，
    重跑通过。为了让 CI 能自证偶发而不掩盖真红，ci-test-shards.sh 加了
    "失败分片重跑一次"的防御层。本脚本证明三种情形：

      1. 确定通过       → [OK]，退出码 0
      2. 确定失败       → 首次失败 + 重跑仍失败 → [FAIL]，退出码 1（真红不掩盖）
      3. 首次失败二次通过 → [FLAKY] 警告 + 首次失败证据保留，退出码 0（偶发自证）

    用 fake dotnet（bash 脚本）模拟测试进程，不依赖 .NET/网络，秒级完成。

    每个 case 输出一行：CASE <id> PASS|FAIL|SKIP <ms> <evidence>
#>

param(
    # 本套件验证 CI 测试分片脚本的逻辑，不依赖 jcc exe；保留参数以兼容 Run-Acceptance.ps1 统一调用。
    [string]$Exe = "",
    [int]$TimeoutSec = 60
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
$shardScript = Join-Path $repoRoot "non_deliverables_tools/scripts/ci-test-shards.sh"
$runDir = New-AcceptanceRunDir "ci-shard-retry"

if (-not (Test-Path $shardScript)) { throw "找不到 ci-test-shards.sh: $shardScript" }

# 构造一个临时 bin 目录，里面放可控的 dotnet 替身。
# 替身从 $FAKE_DOTNET_MODE 读行为：pass / fail / flaky。
# flaky 模式用状态文件判断"第几次调用"：第二次起返回成功。
$fakeBin = Join-Path $runDir "fakebin"
New-Item -ItemType Directory -Force -Path $fakeBin | Out-Null
$fakeDotnet = Join-Path $fakeBin "dotnet"
@'
#!/usr/bin/env bash
# 替身 dotnet：只关心调用次数与期望行为，不真的跑测试。
state="${SHARD_FAKE_STATE:?missing state file}"
mode="${SHARD_FAKE_MODE:?missing mode}"
n=0
[ -f "$state" ] && n="$(cat "$state")"
n=$((n + 1))
echo "$n" >"$state"

case "$mode" in
  pass)
    echo "Passed Fake.Tests.AlwaysPass [1 ms]"
    echo "Test Run Successful."
    exit 0
    ;;
  fail)
    echo "  Failed Fake.Tests.AlwaysFail [2 ms]"
    echo "  Error Message:"
    echo "     Assert.Equal() Failure: expected 1, actual 2"
    echo "  Stack Trace:"
    echo "     at Fake.Tests.AlwaysFail.Run()"
    echo "Test Run Failed."
    echo "     Failed: 1"
    exit 1
    ;;
  flaky)
    if [ "$n" -eq 1 ]; then
      echo "  Failed Fake.Tests.SometimesFlaky [3 ms]"
      echo "  Error Message:"
      echo "     Assert.True() Failure: slow-machine timing drift"
      echo "  Stack Trace:"
      echo "     at Fake.Tests.SometimesFlaky.Run()"
      echo "Test Run Failed."
      echo "     Failed: 1"
      exit 1
    fi
    echo "Passed Fake.Tests.SometimesFlaky [3 ms]"
    echo "Test Run Successful."
    exit 0
    ;;
esac
exit 2
'@ | Set-Content -Path $fakeDotnet -Encoding utf8
chmod +x $fakeDotnet

function Invoke-ShardCase {
    param(
        [string]$Mode,
        [string]$Retry,
        [string]$CaseId,
        [int]$Parallelism = 2
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $stateFile = Join-Path $runDir "$CaseId.state"
    Remove-Item $stateFile -Force -ErrorAction SilentlyContinue
    $env:PATH = "$fakeBin$([System.IO.Path]::PathSeparator)$env:PATH"
    $env:SHARD_FAKE_MODE = $Mode
    $env:SHARD_FAKE_STATE = $stateFile
    $env:SHARD_RETRY = $Retry

    $outFile = Join-Path $runDir "$CaseId.out"
    $errFile = Join-Path $runDir "$CaseId.err"
    try {
        bash $shardScript proj $Parallelism "Fake.Tests.csproj" >$outFile 2>$errFile
        $exitCode = $LASTEXITCODE
    } catch {
        $exitCode = 99
    } finally {
        Remove-Item Env:SHARD_FAKE_MODE -ErrorAction SilentlyContinue
        Remove-Item Env:SHARD_FAKE_STATE -ErrorAction SilentlyContinue
        Remove-Item Env:SHARD_RETRY -ErrorAction SilentlyContinue
        $env:PATH = ($env:PATH -split [System.IO.Path]::PathSeparator | Where-Object { $_ -ne $fakeBin }) -join [System.IO.Path]::PathSeparator
    }
    $sw.Stop()
    $out = Get-Content $outFile -Raw -Encoding utf8
    $err = Get-Content $errFile -Raw -Encoding utf8
    return [pscustomobject]@{
        ExitCode = $exitCode
        Out      = $out
        Err      = $err
        Elapsed  = [int]$sw.ElapsedMilliseconds
    }
}

function Write-CaseResult {
    param([string]$Id, [bool]$Pass, [int]$Ms, [string]$Evidence)
    $status = if ($Pass) { "PASS" } else { "FAIL" }
    Write-Output ("CASE {0} {1} {2} {3}" -f $Id, $status, $Ms, $Evidence)
    if (-not $Pass) { $script:AcceptanceFailures++ }
}

# 场景 1：确定通过 → 退出 0，输出 [OK]
$r1 = Invoke-ShardCase -Mode "pass" -Retry "1" -CaseId "pass"
Write-CaseResult "CI-RETRY-PASS" ($r1.ExitCode -eq 0 -and $r1.Out -match "\[OK\]") `
    $r1.Elapsed "exit=$($r1.ExitCode)"

# 场景 2：确定失败（重跑仍失败）→ 退出 1，输出两次 FAIL + 证据
$r2 = Invoke-ShardCase -Mode "fail" -Retry "1" -CaseId "fail"
$evidenceKept = $r2.Out -match "Assert.Equal\(\) Failure" -and $r2.Err -match "deterministic|真红|FAIL"
Write-CaseResult "CI-RETRY-TRUEFAIL" ($r2.ExitCode -eq 1 -and $evidenceKept) `
    $r2.Elapsed "exit=$($r2.ExitCode)"

# 场景 3：首次失败、重跑通过 → 退出 0，输出 [FLAKY] 且保留首次失败的栈帧证据
$r3 = Invoke-ShardCase -Mode "flaky" -Retry "1" -CaseId "flaky"
$flakyMarked = $r3.Out -match "\[FLAKY\]" -or $r3.Err -match "\[FLAKY\]"
$evidenceRetained = $r3.Out -match "slow-machine timing drift"
Write-CaseResult "CI-RETRY-FLAKY" ($r3.ExitCode -eq 0 -and $flakyMarked -and $evidenceRetained) `
    $r3.Elapsed "exit=$($r3.ExitCode),flaky=$flakyMarked,evidence=$evidenceRetained"

# 场景 4：关闭重试（SHARD_RETRY=0）时，flaky 也应红灯（证明开关有效）
$r4 = Invoke-ShardCase -Mode "flaky" -Retry "0" -CaseId "flaky-noretry"
Write-CaseResult "CI-RETRY-DISABLED" ($r4.ExitCode -eq 1) `
    $r4.Elapsed "exit=$($r4.ExitCode)"

# 场景 5：parallelism=1（Windows CI job 将用的串行模式）—— 证明 flaky 重试在串行下同样成立。
# Windows runner 的 shell:bash 即 Git Bash，上面四场景已在此环境实跑；本 CASE 锁定
# Windows 实际传入的 parallelism=1 组合，避免"2 路能跑就假设 1 路也行"的想当然。
$r5 = Invoke-ShardCase -Mode "flaky" -Retry "1" -CaseId "flaky-p1" -Parallelism 1
$flakyMarked5 = $r5.Out -match "\[FLAKY\]" -or $r5.Err -match "\[FLAKY\]"
Write-CaseResult "CI-RETRY-SERIAL-P1" ($r5.ExitCode -eq 0 -and $flakyMarked5) `
    $r5.Elapsed "exit=$($r5.ExitCode),flaky=$flakyMarked5"

if ($script:AcceptanceFailures -gt 0) { exit 1 }
