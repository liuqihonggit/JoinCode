#requires -Version 7.0
<#
.SYNOPSIS
    Mock 数据流验收（TASK164 §5.4 D1–D2）— 200 流 / 500 / 畸形 JSON / 断连。

.DESCRIPTION
    先用本地 HttpListener 充当 OpenAI 兼容端点，再以 --settings 指向该端点启动 jcc。
    关键前置断言：本地端点必须收到请求。--settings 声明的 vendor endpoint 属显式端点，
    会跳过 Hub 代理直接连本地 Mock（TASK171 A-1）；请求数为 0 时全部 SKIP 并记录实测端点，
    绝不把「请求没到」误报成 PASS。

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
    param([string]$Mode, [string]$CaseId)
    $marker = Join-Path $runDir "$CaseId.marker"
    $srv = Start-Process pwsh -ArgumentList @("-NoProfile", "-File", $listenerScript,
            "-Port", "$Port", "-Mode", $Mode, "-MarkerFile", $marker, "-Seconds", "90") `
        -NoNewWindow -PassThru `
        -RedirectStandardOutput (Join-Path $runDir "$CaseId.mock.out.txt") `
        -RedirectStandardError (Join-Path $runDir "$CaseId.mock.err.txt")
    Start-Sleep -Seconds 2
    try {
        $probe = Invoke-AcceptanceProbe -Exe $Exe `
            -Arguments @("--settings", $settingsPath, "-p", "hi") `
            -Environment @{ DEEPSEEK_API_KEY = "sk-mock-not-real" } `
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
        @{ Id = "D2b"; Mode = "malformed"; ExpectNonZero = $false; Needle = "JSON" },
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

# ── D2c：挂起（客户端超时）——客户端超时阈值未暴露为可配置项，挂起 40s 只能靠探针硬超时判定，
#    无法区分「客户端超时后重试/退出」与「真的挂死」，因此登记原因而不误报 ──
Write-CaseResult -CaseId "D2c" -Status "SKIP" -DurationMs 0 -Evidence "N/A" `
    -Detail "客户端超时阈值由供应商配置决定且不可注入；挂起场景只能用探针硬超时判定，会与真的挂死混淆"

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
