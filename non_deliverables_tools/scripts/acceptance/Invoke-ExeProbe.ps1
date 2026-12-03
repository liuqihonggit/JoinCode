#requires -Version 7.0
<#
.SYNOPSIS
    通用 exe 启动探针 — 硬超时、退出码断言、日志取证、进程树清理。

.DESCRIPTION
    用于 TASK170 纵深防御验收。所有 jcc 真机验收必须经由此探针，
    禁止在脚本里裸启动进程（否则超时会变成"挂起"）。
    实现刻意使用 Start-Process + 文件重定向，避免管道死锁。

.PARAMETER Exe
    exe 路径；相对路径按仓库根解析。

.PARAMETER Arguments
    传给 exe 的参数数组（含空格的参数会自动加引号）。

.PARAMETER Environment
    额外环境变量（覆盖继承值）。

.PARAMETER TimeoutSec
    硬超时；超时杀进程树并以 124 退出。

.PARAMETER ExpectedExitCodes
    允许的退出码集合；不匹配以 1 退出。

.PARAMETER Name
    证据目录名后缀。

.PARAMETER PassThru
    返回结果对象而不设置脚本退出码（供 Run-Acceptance 汇总）。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [string[]]$Arguments = @("--dump-nodes", "--json"),
    [hashtable]$Environment = @{},
    [int]$TimeoutSec = 60,
    [int[]]$ExpectedExitCodes = @(0),
    [string]$Name = "probe",
    [switch]$PassThru
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
if (-not [System.IO.Path]::IsPathRooted($Exe)) {
    $Exe = Join-Path $repoRoot $Exe
}
if (-not (Test-Path $Exe)) {
    Write-Error "exe 不存在: $Exe"
    if (-not $PassThru) { exit 2 }
}

$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$evidenceDir = Join-Path $repoRoot ".xxx/logs/acceptance/$stamp-$Name"
New-Item -ItemType Directory -Force -Path $evidenceDir | Out-Null
$outPath = Join-Path $evidenceDir "stdout.txt"
$errPath = Join-Path $evidenceDir "stderr.txt"
$inPath = Join-Path $evidenceDir "stdin.empty"
[System.IO.File]::WriteAllText($inPath, "", [System.Text.UTF8Encoding]::new($false))

# 参数逐一加引号，避免 Start-Process 的字符串拼接破坏含空格参数。
$quoted = foreach ($arg in $Arguments) {
    if ($arg -match '[\s"]') { '"' + ($arg -replace '"', '\"') + '"' } else { $arg }
}

$previousEnv = @{}
foreach ($key in $Environment.Keys) {
    $previousEnv[$key] = [System.Environment]::GetEnvironmentVariable($key, "Process")
    [System.Environment]::SetEnvironmentVariable($key, [string]$Environment[$key], "Process")
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$process = Start-Process -FilePath $Exe `
    -ArgumentList $quoted `
    -WorkingDirectory $repoRoot `
    -RedirectStandardOutput $outPath `
    -RedirectStandardError $errPath `
    -RedirectStandardInput $inPath `
    -NoNewWindow -PassThru
$timedOut = -not $process.WaitForExit($TimeoutSec * 1000)
if ($timedOut) {
    try { & taskkill.exe /PID $process.Id /T /F *> $null } catch {
        try { $process.Kill($true) } catch { }
    }
    $process.WaitForExit(10000) | Out-Null
}
$sw.Stop()

foreach ($key in $previousEnv.Keys) {
    [System.Environment]::SetEnvironmentVariable($key, $previousEnv[$key], "Process")
}

$exitCode = if ($timedOut) { 124 } else { $process.ExitCode }
$passed = (-not $timedOut) -and ($ExpectedExitCodes -contains $exitCode)

$result = [pscustomobject]@{
    case       = $Name
    pass       = $passed
    exitCode   = $exitCode
    expected   = ($ExpectedExitCodes -join ",")
    timedOut   = $timedOut
    durationMs = $sw.ElapsedMilliseconds
    exe        = $Exe
    arguments  = ($Arguments -join " ")
    stdoutPath = $outPath
    stderrPath = $errPath
}

if ($PassThru) {
    # 供其他脚本点源调用：只返回对象，避免污染管道。
    return $result
}

"PROBE_RESULT " + ($result | ConvertTo-Json -Compress)

if (-not $passed) {
    $stderr = if (Test-Path $errPath) { Get-Content $errPath -Raw -Encoding utf8 } else { "" }
    $tail = ($stderr -split "`n" | Select-Object -Last 30) -join "`n"
    if ($tail) { Write-Host "--- stderr tail ---`n$tail" }
}

if ($timedOut) { exit 124 }
if ($passed) { exit 0 }
exit 1
