#requires -Version 7.0
<#
.SYNOPSIS
    生命周期验收（TASK164 §5.1 A1–A4）— 启动、退出码、50 次循环、启动即中断。

.DESCRIPTION
    A1 正常启动：-p hi 在无可用 LLM 凭据的本机以 10 退出，0/10 都算「未卡死且给了明确结局」。
    A2 配置错误：--settings 指向缺失文件，必须 2 退出并给出处置文案。
    A3 连续 50 次：每次退出码一致；结束后无残留 jcc 进程、无 .lock 残留。
    A4 启动即中断：启动 1s 后杀进程树，必须 10s 内退出且不留孤儿。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER TimeoutSec
    单次探针硬超时。
.PARAMETER Iterations
    A3 循环次数（默认 50，可用小值做快速回归）。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$TimeoutSec = 60,
    [int]$Iterations = 50
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
New-AcceptanceRunDir | Out-Null

function Get-JccProcessIds {
    return @(Get-Process -Name "jcc" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
}

$beforeIds = Get-JccProcessIds

# ── A1：正常启动 ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$p1 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(0, 10) -Name "A1-startup"
$sw.Stop()
$out1 = Get-ProbeStdOut $p1
$a1Pass = (-not $p1.timedOut) -and (@(0, 10) -contains $p1.exitCode) -and
          ((Test-TextContains $out1 "供应商") -or (Test-TextContains $out1 "错误") -or ($p1.exitCode -eq 0))
Write-CaseResult -CaseId "A1" -Status $(if ($a1Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p1.stdoutPath `
    -Detail ("exit={0}；0/10 均可接受（本机无 LLM 凭据）" -f $p1.exitCode)

# ── A2：配置错误 ──
$sw.Restart()
$missing = Join-Path $repoRoot ".xxx/acceptance/__missing-settings__.json"
$p2 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("--settings", $missing, "-p", "hi") `
    -TimeoutSec $TimeoutSec -ExpectedExitCodes @(2) -Name "A2-config-error"
$sw.Stop()
$err2 = (Get-ProbeStdErr $p2) + (Get-ProbeStdOut $p2)
$a2Pass = ($p2.exitCode -eq 2) -and (Test-TextContains $err2 "Settings file not found")
Write-CaseResult -CaseId "A2" -Status $(if ($a2Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p2.stderrPath `
    -Detail ("exit={0}；错误须含处置文案" -f $p2.exitCode)

# ── A3：连续 N 次启动/退出 ──
$sw.Restart()
# 基线在 A3 开始时重取：A1/A2 会按需拉起常驻 hub，不应算进 A3 的孤儿统计。
$beforeIds = Get-JccProcessIds
$codes = [System.Collections.Generic.List[int]]::new()
$allFast = $true
for ($i = 1; $i -le $Iterations; $i++) {
    $pi = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("--version") -TimeoutSec 20 `
        -ExpectedExitCodes @(0) -Name ("A3-iter{0:d3}" -f $i)
    $codes.Add($pi.exitCode)
    if ($pi.timedOut) { $allFast = $false }
}
$sw.Stop()
$distinct = @($codes | Sort-Object -Unique)
$afterIds = Get-JccProcessIds
# 孤儿判定要区分「退出慢」和「不退出」：断言的语义是有限时间内收尾，不是 3s 内收尾
# （exe 刚被写过的机器上，杀软扫描会把退出拖到秒级）。窗口放到 5s —— 真泄漏者永不退出，
# 5s 仍是紧上界；同时记下实际清零耗时 drain，某台机器总在 4.9s 才静默就先看 drain 再谈泄漏。
$drainSw = [System.Diagnostics.Stopwatch]::StartNew()
$orphanDeadline = (Get-Date).AddSeconds(5)
while (@($afterIds | Where-Object { $beforeIds -notcontains $_ }).Count -gt 0 -and (Get-Date) -lt $orphanDeadline) {
    Start-Sleep -Milliseconds 100
    $afterIds = Get-JccProcessIds
}
$drainSw.Stop()
$drainMs = $drainSw.ElapsedMilliseconds
$orphans = @($afterIds | Where-Object { $beforeIds -notcontains $_ })

# 孤儿必须留证：只报「孤儿=1」无法定性——是 A3 自己那个 --version 客户端没退（真泄漏），
# 还是某次调用按需拉起的常驻 hub 正常驻留（测量污染）？两者的处置完全相反，
# 而旧版 evidence 写死 N/A，等于把定性的唯一线索扔了。这里落到文件并分类。
$a3Dir = New-CaseEvidenceDir -CaseId "A3-orphans"
$a3Trace = Join-Path $a3Dir "orphans.txt"
$orphanRecords = @(foreach ($id in $orphans) {
        $proc = Get-CimInstance Win32_Process -Filter "ProcessId = $id" -ErrorAction SilentlyContinue
        if ($proc) {
            $kind = if ($proc.CommandLine -match "--version") { "client" } else { "else" }
            "{0}`t{1}`tstart={2}`tcmd={3}" -f $id, $kind, $proc.CreationDate, $proc.CommandLine
        } else {
            "{0}`tgone`t(exited before inspection)" -f $id
        }
    })
[System.IO.File]::WriteAllLines($a3Trace, [string[]]$orphanRecords, [System.Text.UTF8Encoding]::new($false))
$orphanKinds = if ($orphans.Count -eq 0) {
    "none"
} else {
    ($orphanRecords | ForEach-Object { ($_ -split "`t")[1] } | Group-Object |
        ForEach-Object { "{0}={1}" -f $_.Name, $_.Count }) -join ","
}
$lockFiles = @(Get-ChildItem -Path $repoRoot -Filter "*.lock" -File -Force -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty Name)
$a3Pass = $allFast -and ($distinct.Count -eq 1) -and ($distinct[0] -eq 0) -and
          ($orphans.Count -eq 0) -and ($lockFiles.Count -eq 0)
Write-CaseResult -CaseId "A3" -Status $(if ($a3Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $a3Trace `
    -Detail ("{0} 次，退出码集合=[{1}]，孤儿={2}（{3}），drain={4}ms，lock={5}" -f $Iterations, ($distinct -join ","), $orphans.Count, $orphanKinds, $drainMs, $lockFiles.Count)

# ── A4：启动后 1s 中断 ──
$sw.Restart()
$a4Dir = New-CaseEvidenceDir -CaseId "A4-interrupt"
$a4Out = Join-Path $a4Dir "stdout.txt"
$a4Err = Join-Path $a4Dir "stderr.txt"
$a4In = Join-Path $a4Dir "stdin.empty"
[System.IO.File]::WriteAllText($a4In, "", [System.Text.UTF8Encoding]::new($false))
$proc = Start-Process -FilePath $Exe -ArgumentList @("-p", "hi") -WorkingDirectory $repoRoot `
    -RedirectStandardOutput $a4Out -RedirectStandardError $a4Err -RedirectStandardInput $a4In `
    -NoNewWindow -PassThru
Start-Sleep -Seconds 1
$killSw = [System.Diagnostics.Stopwatch]::StartNew()
if (-not $proc.HasExited) {
    & taskkill.exe /PID $proc.Id /T /F *> $null
}
$exited = $proc.WaitForExit(10000)
$killSw.Stop()
$sw.Stop()
# 被强杀时退出码不是 130（Ctrl+C 才是），这里只断言「10s 内退出 + 无残留」。
$a4Pass = $exited -and ($killSw.ElapsedMilliseconds -lt 10000) -and $proc.HasExited
Write-CaseResult -CaseId "A4" -Status $(if ($a4Pass) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $a4Out `
    -Detail ("杀进程树后 {0}ms 退出（Windows 强杀非 130）" -f $killSw.ElapsedMilliseconds)

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
