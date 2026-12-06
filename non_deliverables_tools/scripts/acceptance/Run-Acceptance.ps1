#requires -Version 7.0
<#
.SYNOPSIS
    纵深防御验收总入口 — 串行跑全部 suite，汇总 CASE 结果，输出 summary.json / summary.md。

.DESCRIPTION
    TASK170 §3.10。禁止并行起 jcc（CPU/文件缓存争用会把正常耗时拖成超时）。
    suite 可为 .ps1 或 .py（attack_cli.py 攻击探针），两者都输出一行一个 CASE，统一汇总。
    GIF 录制依赖带 gdigrab 的 FFmpeg（查找顺序见 Record-RunGif.ps1 头部）。
    每个 suite 的原始输出落 .xxx/logs/acceptance/<run>/<suite>.log，汇总结果与退出码：
      全 PASS/SKIP → 0；任一 FAIL → 1。
    SKIP 必须带原因（suite 内已打印），汇总表原样保留，便于回填任务文档。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER Cases
    只汇总这些 case id（suite 仍会完整执行，避免同一进程内裁剪逻辑分叉）。
.PARAMETER Suites
    只跑这些 suite（按文件名去扩展名，如 Test-Lifecycle）。默认全跑，改动域明确时用它把验收压到十几秒。
.PARAMETER NoGif
    跳过 Record-RunGif（约 8 秒的演示录制，改代码路径时不产生价值）。
.PARAMETER WithTui
    追加真机 TUI 套件 Test-TuiTranscriptPage（开窗口 + 抢前台 + 采屏，默认关闭）。
.PARAMETER SuiteTimeoutSec
    单个 suite 的硬超时。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$TimeoutSec = 60,
    [string[]]$Cases = @(),
    [string[]]$Suites = @(),
    [switch]$NoGif,
    [switch]$WithTui,
    [int]$SuiteTimeoutSec = 900
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
$runDir = New-AcceptanceRunDir
$suiteList = @(
    "Test-Lifecycle.ps1",
    "Test-SwitchEarlyExit.ps1",
    "Test-ResourceErrors.ps1",
    "Test-TuiBounds.ps1",
    "Test-TimeRollback.ps1",
    "Test-FaultInjection.ps1",
    "Test-MockStreams.ps1",
    "attack_cli.py",
    "Test-CapabilityComposition.ps1",
    "Test-CiShardRetry.ps1",
    "Test-StartupMeasureModes.ps1",
    "Test-TaskDocGate.ps1",
    "Record-RunGif.ps1"
)

$allCases = [System.Collections.Generic.List[object]]::new()
if ($NoGif) { $suiteList = @($suiteList | Where-Object { $_ -ne "Record-RunGif.ps1" }) }
# TASK175 — 真机 TUI 套件要开窗口 + 抢前台 + 采屏，默认不跑（CI/无人值守会被前台窗口干扰）；
# 改 TUI 渲染/键鼠路径时加 -WithTui 让它进汇总。
if ($WithTui) {
    $suiteList += "Test-TuiTranscriptPage.ps1"
    # diff 分区单开一套：它要 read→edit 产 structuredPatch，塞进 rich 会打乱那套四趟编排。
    $suiteList += "Test-TuiTranscriptDiff.ps1"
    # TASK181 — 流式路径（正文重复 / 制表符展开 / 翻页键）只在 Windows Terminal 里成立：
    # conhost 会被 StreamingPreviewPolicy 关掉逐字流式，这条链路在别的套件里走不到。
    $suiteList += "Test-TuiStreamingParity.ps1"
}
if ($Suites.Count -gt 0) {
    $requested = @($Suites | ForEach-Object { if ($_.EndsWith(".ps1")) { $_ } else { "$_.ps1" } })
    $unknown = @($requested | Where-Object { $suiteList -notcontains $_ })
    if ($unknown.Count -gt 0) {
        throw "未知 suite: $($unknown -join ', ')（可选: $($suiteList -join ', ')）"
    }
    $suiteList = $requested
}
foreach ($suite in $suiteList) {
    $suitePath = Join-Path $PSScriptRoot $suite
    if (-not (Test-Path $suitePath)) {
        Write-Host "SKIP suite $suite（文件不存在）"
        continue
    }
    $logPath = Join-Path $runDir ("{0}.log" -f [System.IO.Path]::GetFileNameWithoutExtension($suite))
    Write-Host "── suite: $suite ──"
    if ($suite.EndsWith(".py")) {
        # Python 攻击探针：输出同样是一行一个 CASE，由下方同一段正则汇总
        $proc = Start-Process python -ArgumentList @("-u", $suitePath, "--exe", $Exe) `
            -NoNewWindow -PassThru -RedirectStandardOutput $logPath `
            -RedirectStandardError (Join-Path $runDir ("{0}.err.log" -f [System.IO.Path]::GetFileNameWithoutExtension($suite)))
    } else {
    $suiteArgs = @("-NoProfile", "-File", $suitePath, "-Exe", $Exe)
    if ($suite -ne "Record-RunGif.ps1") { $suiteArgs += @("-TimeoutSec", "$TimeoutSec") }
    $proc = Start-Process pwsh -ArgumentList $suiteArgs `
        -NoNewWindow -PassThru `
        -RedirectStandardOutput $logPath `
        -RedirectStandardError (Join-Path $runDir ("{0}.err.log" -f [System.IO.Path]::GetFileNameWithoutExtension($suite)))
    }
    if (-not $proc.WaitForExit($SuiteTimeoutSec * 1000)) {
        try { & taskkill.exe /PID $proc.Id /T /F *> $null } catch { }
        Add-Content -Path $logPath -Value ("CASE {0} FAIL {1} N/A | suite 超时（{2}s）" -f $suite, ($SuiteTimeoutSec * 1000), $SuiteTimeoutSec)
    }
    $lines = if (Test-Path $logPath) { Get-Content $logPath -Encoding utf8 } else { @() }
    foreach ($line in $lines) {
        $line | Write-Host
        $m = [regex]::Match($line, '^CASE\s+(\S+)\s+(PASS|FAIL|SKIP)\s+(\d+)\s+(\S*)(?:\s+\|\s+(.*))?$')
        if (-not $m.Success) {
            # 以 CASE 开头却解析不了 = 这一条不会进汇总。静默丢弃等于把失败藏起来
            # （TASK181 就踩过：evidence 里带了空格，PASS 行整条消失，汇总数字对不上才发现）。
            # 一律按 FAIL 记账，并指名到行，逼着那个用例把 evidence 写成单 token。
            if ($line -match '^CASE\s') {
                $badId = ([regex]::Match($line, '^CASE\s+(\S+)')).Groups[1].Value
                $allCases.Add([pscustomobject]@{
                        suite      = [System.IO.Path]::GetFileNameWithoutExtension($suite)
                        case       = if ($badId) { "$badId#UNPARSABLE" } else { "UNPARSABLE" }
                        status     = "FAIL"
                        durationMs = 0
                        evidence   = "N/A"
                        detail     = "CASE 行格式不合法（evidence 必须是单 token，用逗号而非空格）：$line"
                    })
            }

            continue
        }
        $caseId = $m.Groups[1].Value
        if ($Cases.Count -gt 0 -and $Cases -notcontains $caseId) { continue }
        $allCases.Add([pscustomobject]@{
                suite      = [System.IO.Path]::GetFileNameWithoutExtension($suite)
                case       = $caseId
                status     = $m.Groups[2].Value
                durationMs = [long]$m.Groups[3].Value
                evidence   = $m.Groups[4].Value
                detail     = $m.Groups[5].Value
            })
    }
}

$passCount = @($allCases | Where-Object status -eq "PASS").Count
$failCount = @($allCases | Where-Object status -eq "FAIL").Count
$skipCount = @($allCases | Where-Object status -eq "SKIP").Count

$summary = [pscustomobject]@{
    generatedAt = (Get-Date).ToString("s")
    exe         = $Exe
    runDir      = $runDir
    total       = $allCases.Count
    pass        = $passCount
    fail        = $failCount
    skip        = $skipCount
    cases       = $allCases.ToArray()
}
$jsonPath = Join-Path $runDir "summary.json"
$summary | ConvertTo-Json -Depth 5 | Set-Content -Path $jsonPath -Encoding utf8

$md = [System.Text.StringBuilder]::new()
[void]$md.AppendLine("# 验收汇总 $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
[void]$md.AppendLine()
[void]$md.AppendLine("- exe: ``$Exe``")
[void]$md.AppendLine("- 结果: PASS=$passCount FAIL=$failCount SKIP=$skipCount")
[void]$md.AppendLine()
[void]$md.AppendLine("| suite | case | 结果 | 耗时ms | 证据 | 说明 |")
[void]$md.AppendLine("|---|---|---|---|---|---|")
foreach ($c in $allCases) {
    [void]$md.AppendLine(("| {0} | {1} | {2} | {3} | {4} | {5} |" -f $c.suite, $c.case, $c.status, $c.durationMs, $c.evidence, ($c.detail -replace '\|', '/')))
}
$mdPath = Join-Path $runDir "summary.md"
[System.IO.File]::WriteAllText($mdPath, $md.ToString(), [System.Text.UTF8Encoding]::new($false))

Write-Host ""
Write-Host ("汇总: PASS={0} FAIL={1} SKIP={2} → {3}" -f $passCount, $failCount, $skipCount, $mdPath)
if ($failCount -gt 0) { exit 1 }
exit 0
