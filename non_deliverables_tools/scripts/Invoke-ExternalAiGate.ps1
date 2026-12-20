# Invoke-ExternalAiGate.ps1 — 外部 AI 修改 JCC 的统一门禁入口（DSG071）
# 一次运行完成: 证据快照(diff) → 构建 → 可选测试 → 快速静态门禁 → PASS/FAIL 汇总，日志落 .xxx/logs/。
# 不改 git、不提交、不推送；退出码 0=全部通过，1=存在失败。
#
# 用法:
#   pwsh non_deliverables_tools/scripts/Invoke-ExternalAiGate.ps1 -Worktree D:\project\w3-ai-fix-trace
#   pwsh ... -Worktree <path> -Full
#   pwsh ... -Worktree <path> -TestProjects test/unit/host.tests/Host.Tests.csproj -TestFilter "FullyQualifiedName~CliSubCommandEnumTests"
param(
    [string]$Worktree = "",
    [switch]$Full,
    [string[]]$TestProjects = @(),
    [string]$TestFilter = "",
    [switch]$RequireTests,
    [switch]$SkipStatic,
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Continue"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$scriptDir = $PSScriptRoot
$repoRoot = Split-Path -Parent (Split-Path -Parent $scriptDir)
if ([string]::IsNullOrWhiteSpace($Worktree)) { $Worktree = $repoRoot }
$Worktree = [System.IO.Path]::GetFullPath($Worktree)
if (-not (Test-Path -LiteralPath $Worktree)) {
    Write-Host "[FAIL] worktree 不存在: $Worktree" -ForegroundColor Red
    exit 1
}

$logDir = Join-Path $repoRoot ".xxx/logs"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$logFile = Join-Path $logDir "external-ai-gate-$stamp.log"
$script:results = [System.Collections.Generic.List[string]]::new()
$script:failed = 0

function Write-GateLine {
    param([string]$Line, [string]$Color = "Gray")
    Write-Host $Line -ForegroundColor $Color
    Add-Content -LiteralPath $logFile -Value $Line -Encoding UTF8
}

function Invoke-GateStep {
    param([string]$Name, [string[]]$Command)
    Write-GateLine ""
    Write-GateLine "=== $Name ===" Cyan
    Write-GateLine ("$ " + ($Command -join " "))
    & $Command[0] @($Command | Select-Object -Skip 1) 2>&1 | ForEach-Object {
        $text = $_.ToString()
        Write-Host $text
        Add-Content -LiteralPath $logFile -Value $text -Encoding UTF8
    }
    $code = $LASTEXITCODE
    if ($code -eq 0) {
        $script:results.Add("PASS  $Name")
        Write-GateLine "[PASS] $Name" Green
    } else {
        $script:results.Add("FAIL  $Name (exit=$code)")
        $script:failed++
        Write-GateLine "[FAIL] $Name (exit=$code)" Red
    }
}

Push-Location $Worktree
try {
    Write-GateLine "External AI Gate — $stamp" Cyan
    Write-GateLine "worktree: $Worktree"
    Write-GateLine "log: $logFile"

    $gitCmd = Get-Command git -ErrorAction SilentlyContinue
    if ($null -ne $gitCmd) {
        $branch = (& git rev-parse --abbrev-ref HEAD 2>&1 | Select-Object -First 1)
        $head = (& git rev-parse --short HEAD 2>&1 | Select-Object -First 1)
        Write-GateLine "git: branch=$branch head=$head"
        Write-GateLine "--- git status --short ---"
        (& git status --short 2>&1) | ForEach-Object { Write-GateLine $_ }
        Write-GateLine "--- git diff --stat ---"
        (& git diff --stat 2>&1) | ForEach-Object { Write-GateLine $_ }
    } else {
        Write-GateLine "[WARN] 未找到 git，跳过 diff 证据快照" Yellow
    }

    $buildScript = Join-Path $Worktree "non_deliverables_tools/scripts/Build-AllDomains.ps1"
    if (-not (Test-Path -LiteralPath $buildScript)) {
        $buildScript = Join-Path $scriptDir "Build-AllDomains.ps1"
    }
    $pwshCmd = (Get-Process -Id $PID).Path
    $buildArgs = @($buildScript, "-Configuration", $Configuration)
    if (-not $Full) { $buildArgs += "-Changed" }
    Invoke-GateStep -Name "build" -Command (@($pwshCmd, "-NoProfile", "-File") + $buildArgs)

    if ($TestProjects.Count -eq 0) {
        $msg = "tests (未指定 -TestProjects，跳过)"
        $script:results.Add("SKIP  tests")
        Write-GateLine "[SKIP] $msg" Yellow
        if ($RequireTests) {
            $script:results.Add("FAIL  tests required")
            $script:failed++
            Write-GateLine "[FAIL] 指定了 -RequireTests 但未提供 -TestProjects" Red
        }
    } else {
        foreach ($project in $TestProjects) {
            $projectPath = if ([System.IO.Path]::IsPathRooted($project)) { $project } else { Join-Path $Worktree $project }
            if (-not (Test-Path -LiteralPath $projectPath)) {
                $script:results.Add("FAIL  test project missing: $project")
                $script:failed++
                Write-GateLine "[FAIL] 测试项目不存在: $projectPath" Red
                continue
            }
            $testArgs = @("test", $projectPath, "-c", $Configuration, "--no-restore", "--nologo", "-v", "minimal")
            if (-not [string]::IsNullOrWhiteSpace($TestFilter)) { $testArgs += @("--filter", $TestFilter) }
            Invoke-GateStep -Name "test:$project" -Command (@("dotnet") + $testArgs)
        }
    }

    if (-not $SkipStatic) {
        $staticScripts = @(
            "non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py",
            "non_deliverables_tools/scripts/Verify-AdrNumbering.py"
        )
        $pythonCmd = if ($null -ne (Get-Command python -ErrorAction SilentlyContinue)) { @("python") } elseif ($null -ne (Get-Command py -ErrorAction SilentlyContinue)) { @("py", "-3") } else { @() }
        if ($pythonCmd.Count -eq 0) {
            Write-GateLine "[SKIP] static (未找到 python)" Yellow
            $script:results.Add("SKIP  static")
        } else {
            foreach ($rel in $staticScripts) {
                $scriptPath = Join-Path $Worktree $rel
                if (-not (Test-Path -LiteralPath $scriptPath)) { $scriptPath = Join-Path $scriptDir ([System.IO.Path]::GetFileName($rel)) }
                if (-not (Test-Path -LiteralPath $scriptPath)) {
                    $script:results.Add("SKIP  static:$rel (missing)")
                    continue
                }
                Invoke-GateStep -Name "static:$rel" -Command (@($pythonCmd[0]) + @($pythonCmd | Select-Object -Skip 1) + @($scriptPath))
            }
        }
    }

    Write-GateLine ""
    Write-GateLine "=== Summary ===" Cyan
    foreach ($line in $script:results) { Write-GateLine $line }
    Write-GateLine "log: $logFile"
    if ($script:failed -gt 0) {
        Write-GateLine "[GATE FAIL] $($script:failed) step(s) failed." Red
        exit 1
    }
    Write-GateLine "[GATE PASS]" Green
    exit 0
} finally {
    Pop-Location
}