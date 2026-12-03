#requires -Version 7.0
<#
.SYNOPSIS
    资源错误验收（TASK164 §5.4 D4）— profile 目录缺失、appdata 不可用、settings 被锁定、端口占用。

.DESCRIPTION
    D4-1 profile 目录缺失：JCC_PROFILE_DIR 指向不存在目录 → 必须 fail-closed 且错误含路径与处置。
    D4-2 appdata 指向文件：目录无法创建 → 必须非 0 退出且错误含路径。
    D4-3 settings 被独占锁定：不得崩到未处理异常栈，必须给出可读结局并退出。
    D4-4 端口占用：MockServer 端口被占时必须明确报错退出，不能静默挂起。

.PARAMETER Exe
    jcc.exe 路径。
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
$work = Join-Path $repoRoot ".xxx/acceptance/resource-errors"
New-Item -ItemType Directory -Force -Path $work | Out-Null

# ── D4-1 profile 目录缺失 ──
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$missingDir = Join-Path $work "no-such-profile-dir"
$p1 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("--dump-nodes", "--json") `
    -Environment @{ JCC_PROFILE_DIR = $missingDir } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(1, 2) -Name "D4-1-profile-dir"
$sw.Stop()
$msg1 = (Get-ProbeStdErr $p1) + (Get-ProbeStdOut $p1)
$d41 = ($p1.exitCode -ne 0) -and (Test-TextContains $msg1 "[PROFILE-DIR-NOT-FOUND]") -and
       (Test-TextContains $msg1 "JCC_PROFILE_DIR")
Write-CaseResult -CaseId "D4-1" -Status $(if ($d41) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p1.stderrPath `
    -Detail ("exit={0}；必须含 [PROFILE-DIR-NOT-FOUND] 与处置" -f $p1.exitCode)

# ── D4-2 appdata 指向文件 ──
$sw.Restart()
$appdataFile = Join-Path $work "appdata-as-file"
[System.IO.File]::WriteAllText($appdataFile, "not-a-directory", [System.Text.UTF8Encoding]::new($false))
$p2 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") `
    -Environment @{ JCC_APP_DATA_FOLDER = $appdataFile } -TimeoutSec $TimeoutSec `
    -ExpectedExitCodes @(1, 2) -Name "D4-2-appdata-file"
$sw.Stop()
$msg2 = (Get-ProbeStdErr $p2) + (Get-ProbeStdOut $p2)
$d42 = ($p2.exitCode -ne 0) -and (Test-TextContains $msg2 "appdata-as-file")
Write-CaseResult -CaseId "D4-2" -Status $(if ($d42) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p2.stderrPath `
    -Detail ("exit={0}；错误须含不可用路径" -f $p2.exitCode)

# ── D4-3 settings 被独占锁定 ──
$sw.Restart()
$lockedAppData = Join-Path $work "locked-appdata"
New-Item -ItemType Directory -Force -Path $lockedAppData | Out-Null
$lockedSettings = Join-Path $lockedAppData "settings.json"
[System.IO.File]::WriteAllText($lockedSettings, "{}", [System.Text.UTF8Encoding]::new($false))
$lockStream = [System.IO.File]::Open($lockedSettings, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
try {
    $p3 = Invoke-AcceptanceProbe -Exe $Exe -Arguments @("-p", "hi") `
        -Environment @{ JCC_APP_DATA_FOLDER = $lockedAppData } -TimeoutSec $TimeoutSec `
        -ExpectedExitCodes @(0, 1, 2, 10) -Name "D4-3-locked-settings"
} finally {
    $lockStream.Dispose()
}
$sw.Stop()
$msg3 = (Get-ProbeStdErr $p3) + (Get-ProbeStdOut $p3)
$d43 = (-not $p3.timedOut) -and (-not (Test-TextContains $msg3 "Unhandled exception")) -and
       (-not (Test-TextContains $msg3 "at System."))
Write-CaseResult -CaseId "D4-3" -Status $(if ($d43) { "PASS" } else { "FAIL" }) `
    -DurationMs $sw.ElapsedMilliseconds -Evidence $p3.stderrPath `
    -Detail ("exit={0}；不得以未处理异常栈收场" -f $p3.exitCode)

# ── D4-4 端口占用（MockServer 侧 fail-closed） ──
$sw.Restart()
$mockExe = Join-Path $repoRoot "artifacts/bin/DeepSeek.MockServer/Debug/net10.0/JoinCode.DeepSeek.MockServer.exe"
if (-not (Test-Path $mockExe)) {
    $sw.Stop()
    Write-CaseResult -CaseId "D4-4" -Status "SKIP" -DurationMs $sw.ElapsedMilliseconds -Evidence "N/A" `
        -Detail "MockServer 未编译（缺 $mockExe）；先构建 test/mock/deep_seek.mock_server"
} else {
    $port = 18086
    $holder = Start-Process pwsh -ArgumentList @("-NoProfile", "-Command",
        "`$l=[System.Net.HttpListener]::new();`$l.Prefixes.Add('http://127.0.0.1:$port/');`$l.Start();Start-Sleep -Seconds 30") `
        -NoNewWindow -PassThru
    Start-Sleep -Seconds 2
    $p4 = Invoke-AcceptanceProbe -Exe $mockExe -Arguments @("--port", "$port") -TimeoutSec 20 `
        -ExpectedExitCodes @(1) -Name "D4-4-port-busy"
    Stop-Process -Id $holder.Id -Force -ErrorAction SilentlyContinue
    $sw.Stop()
    $msg4 = (Get-ProbeStdErr $p4) + (Get-ProbeStdOut $p4)
    $d44 = ($p4.exitCode -eq 1) -and (-not $p4.timedOut) -and (Test-TextContains $msg4 "[FATAL]") -and
           ((Test-TextContains $msg4 "in use") -or (Test-TextContains $msg4 "address") -or (Test-TextContains $msg4 "端口"))
    Write-CaseResult -CaseId "D4-4" -Status $(if ($d44) { "PASS" } else { "FAIL" }) `
        -DurationMs $sw.ElapsedMilliseconds -Evidence $p4.stderrPath `
        -Detail ("exit={0}；端口占用须 exit=1 且含 [FATAL] 文案" -f $p4.exitCode)
}

if ((Get-AcceptanceFailures) -gt 0) { exit 1 }
exit 0
