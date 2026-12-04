#requires -Version 7.0
<#
.SYNOPSIS
    Mock 数据流验收（TASK164 §5.4 D1–D2）— 200 流 / 500 / 畸形 JSON / 断连 / 挂起超时。

.DESCRIPTION
    先用本地 HttpListener 充当 OpenAI 兼容端点，再以 --settings 指向该端点启动 jcc。
    关键前置断言：本地端点必须收到请求。--settings 声明的 vendor endpoint 属显式端点，
    会跳过 Hub 代理直接连本地 Mock（TASK171 A-1）；请求数为 0 时全部 SKIP 并记录实测端点，
    绝不把「请求没到」误报成 PASS。

    D2c（挂起）通过产品既有的两个超时开关把「客户端超时」变成可注入项：
    JCC_STREAM_IDLE_TIMEOUT_MS（流空闲看门狗）与 JCC_NON_STREAMING_TIMEOUT_MS（非流式超时）。
    本脚本只注入这两个值，不新增开关、不改默认值 —— 默认值仍是 90s / 300s。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER Port
    本地 Mock 端口。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$Port = 18099,
    [int]$TimeoutSec = 60
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
$runDir = New-AcceptanceRunDir
$settingsPath = Join-Path $runDir "settings-mock.json"
$settingsJson = @"
{
  "current": { "profile": "deepseek-mock" },
  "vendor": {
    "deepseek-mock": {
      "provider": "deepseek",
      "protocol": "openai-compatible",
      "model": "deepseek-chat",
      "endpoint": "http://127.0.0.1:$Port",
      "apiKeyEnvVar": "DEEPSEEK_API_KEY",
      "models": [
        { "id": "deepseek-chat", "displayName": "deepseek-chat", "contextWindow": 65536, "capabilities": { "modalities": ["text"] } }
      ],
      "modelsEndpoint": "models"
    }
  }
}
"@
[System.IO.File]::WriteAllText($settingsPath, $settingsJson, [System.Text.UTF8Encoding]::new($false))
$listenerScript = Join-Path $PSScriptRoot "Invoke-MockEndpoint.ps1"

function Invoke-Scenario {
    param([string]$Mode, [string]$CaseId, [hashtable]$ExtraEnvironment = @{})
    $marker = Join-Path $runDir "$CaseId.marker"
    $mockOut = Join-Path $runDir "$CaseId.mock.out.txt"
    $srv = Start-Process pwsh -ArgumentList @("-NoProfile", "-File", $listenerScript,
            "-Port", "$Port", "-Mode", $Mode, "-MarkerFile", $marker, "-Seconds", "90") `
        -NoNewWindow -PassThru `
        -RedirectStandardOutput $mockOut `
        -RedirectStandardError (Join-Path $runDir "$CaseId.mock.err.txt")
    # 等「真的开始监听」而不是固定 sleep 2s：每个用例省 1s 量级，五个用例合计够
    # 把整个脚本压进 60s 预算；同时避免机器慢时 sleep 不够导致的偶发 0 请求假 SKIP。
    $ready = $false
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ((Test-Path $mockOut) -and (Get-Content $mockOut -Raw -ErrorAction SilentlyContinue) -match "\[MOCK\] listening") {
            $ready = $true
            break
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $ready) { Start-Sleep -Seconds 1 }
    try {
        $environment = @{ DEEPSEEK_API_KEY = "sk-mock-not-real" }
        foreach ($key in $ExtraEnvironment.Keys) { $environment[$key] = [string]$ExtraEnvironment[$key] }
        $probe = Invoke-AcceptanceProbe -Exe $Exe `
            -Arguments @("--settings", $settingsPath, "-p", "hi") `
            -Environment $environment `
            -TimeoutSec $TimeoutSec -ExpectedExitCodes @(0, 10, 1, 2) -Name $CaseId
    } finally {
        Stop-Process -Id $srv.Id -Force -ErrorAction SilentlyContinue
    }
    $requests = 0
    if (Test-Path $marker) {
        $requests = @(Get-Content $marker | Where-Object { $_ -match "\S" }).Count
    }
    return [pscustomobject]@{ Probe = $probe; Requests = $requests; Marker = $marker }
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$d1 = Invoke-Scenario -Mode "ok" -CaseId "D1-ok"
$sw.Stop()
if ($d1.Requests -eq 0) {
    $out = Get-ProbeStdOut $d1.Probe
    $reason = "本地 Mock 收到 0 请求：jcc 实际端点未采用 --settings 覆盖（实测输出会话=" +
              (($out -split "`n" | Where-Object { $_ -match "端点:" } | Select-Object -First 1) -replace "\s+", " ") + "）"
    Write-CaseResult -CaseId "D1" -Status "SKIP" -DurationMs $sw.ElapsedMilliseconds -Evidence $d1.Marker -Detail $reason
} else {
    $text = (Get-ProbeStdOut $d1.Probe)
    $pass = ($d1.Requests -eq 1) -and (Test-TextContains $text "pong") -and ($d1.Probe.exitCode -eq 0)
    Write-CaseResult -CaseId "D1" -Status $(if ($pass) { "PASS" } else { "FAIL" }) `
        -DurationMs $sw.ElapsedMilliseconds -Evidence $d1.Marker `
        -Detail ("requests={0}，exit={1}，出话={2}" -f $d1.Requests, $d1.Probe.exitCode, (Test-TextContains $text "pong"))
}

foreach ($case in @(
        @{ Id = "D2a"; Mode = "status500"; ExpectNonZero = $true; Needle = "500" },
        # 关键字必须来自「畸形响应」本身的失败路径。原先写 JSON，实际命中的是记忆扫描器刷出来的
        # daily-logs JsonException 噪音栈 —— 与本场景无关的假绿，噪音修掉后立刻现形。
        @{ Id = "D2b"; Mode = "malformed"; ExpectNonZero = $false; Needle = "Failed to deserialize chat completion response" },
        @{ Id = "D2d"; Mode = "close"; ExpectNonZero = $true; Needle = "" }
    )) {
    $sw.Restart()
    $r = Invoke-Scenario -Mode $case.Mode -CaseId "$($case.Id)-$($case.Mode)"
    $sw.Stop()
    if ($r.Requests -eq 0) {
        Write-CaseResult -CaseId $case.Id -Status "SKIP" -DurationMs $sw.ElapsedMilliseconds -Evidence $r.Marker `
            -Detail "本地 Mock 收到 0 请求（端点覆盖未生效，同 D1）"
        continue
    }
    $text = (Get-ProbeStdOut $r.Probe) + (Get-ProbeStdErr $r.Probe)
    $noCrashStack = -not (Test-TextContains $text "Unhandled exception")
    $codeOk = if ($case.ExpectNonZero) { $r.Probe.exitCode -ne 0 } else { $true }
    $needleOk = if ($case.Needle) { Test-TextContains $text $case.Needle } else { $true }
    $pass = $noCrashStack -and $codeOk -and $needleOk -and (-not $r.Probe.timedOut)
    Write-CaseResult -CaseId $case.Id -Status $(if ($pass) { "PASS" } else { "FAIL" }) `
        -DurationMs $sw.ElapsedMilliseconds -Evidence $r.Probe.stderrPath `
        -Detail ("requests={0}，exit={1}，无未处理栈={2}，含关键字={3}" -f $r.Requests, $r.Probe.exitCode, $noCrashStack, $needleOk)
}

# ── D2c：挂起（客户端超时）——Mock 收到请求后不回包，靠客户端自身两个超时收口：
#    流空闲看门狗先触发并降级非流式，非流式超时也耗尽 → 聚合失败 → exit 1。
#    两个阈值都是产品既有开关（默认 90s / 300s），本用例只注入 3s，不新增开关、不改默认值。
$sw.Restart()
$d2c = Invoke-Scenario -Mode "hang" -CaseId "D2c-hang" -ExtraEnvironment @{
    JCC_STREAM_IDLE_TIMEOUT_MS   = "3000"
    JCC_NON_STREAMING_TIMEOUT_MS = "3000"
}
$sw.Stop()
if ($d2c.Requests -eq 0) {
    Write-CaseResult -CaseId "D2c" -Status "SKIP" -DurationMs $sw.ElapsedMilliseconds -Evidence $d2c.Marker `
        -Detail "本地 Mock 收到 0 请求（端点覆盖未生效，同 D1）"
} else {
    $text = (Get-ProbeStdOut $d2c.Probe) + (Get-ProbeStdErr $d2c.Probe)
    $noCrashStack = -not (Test-TextContains $text "Unhandled exception")
    $idleHit = Test-TextContains $text "Stream idle timeout"
    # 两路都失败才算「客户端两条路径都收口」；只命中流式超时可能是单路降级被吞。
    $bothHit = Test-TextContains $text "流式和非流式请求均失败"
    $exitOk = $d2c.Probe.exitCode -eq 1
    # 「挂起」与「真的挂死」的分界：必须在 40s 内自行退出（3s + 3s 两个超时 + 启动开销）。
    $fastEnough = $d2c.Probe.durationMs -lt 40000
    $pass = $idleHit -and $bothHit -and $noCrashStack -and $exitOk -and $fastEnough -and (-not $d2c.Probe.timedOut)
    Write-CaseResult -CaseId "D2c" -Status $(if ($pass) { "PASS" } else { "FAIL" }) `
        -DurationMs $sw.ElapsedMilliseconds -Evidence $d2c.Probe.stderrPath `
        -Detail ("requests={0}，exit={1}，含 Stream idle timeout={2}，两路均失败={3}，无未处理栈={4}，进程耗时={5}ms（<40000）" -f `
            $d2c.Requests, $d2c.Probe.exitCode, $idleHit, $bothHit, $noCrashStack, $d2c.Probe.durationMs)
}

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
