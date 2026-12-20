# New-ExternalAiWorktree.ps1 — 为外部 AI 修改 JCC 创建隔离分支 + worktree（DSG071）
# 只创建，不删除、不重置、不推送；回滚由人执行 git switch / git reset --hard / git worktree remove。
#
# 用法:
#   pwsh non_deliverables_tools/scripts/New-ExternalAiWorktree.ps1 -Name fix-trace
#   pwsh non_deliverables_tools/scripts/New-ExternalAiWorktree.ps1 -Name fix-trace -Base origin/main
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')]
    [string]$Name,
    [string]$Base = "HEAD"
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$branch = "ai/$Name"
$worktreePath = [System.IO.Path]::GetFullPath((Join-Path (Split-Path $repoRoot -Parent) "w3-$branch".Replace('/', '-')))
if ($worktreePath -eq $repoRoot) {
    Write-Error "worktree 路径与主仓库相同，拒绝继续: $worktreePath"
    exit 1
}
if (Test-Path -LiteralPath $worktreePath) {
    Write-Error "worktree 目录已存在，拒绝覆盖: $worktreePath"
    exit 1
}

Push-Location $repoRoot
try {
    & git rev-parse --is-inside-work-tree *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Error "当前目录不是 git 仓库: $repoRoot"
        exit 1
    }
    & git show-ref --verify --quiet "refs/heads/$branch"
    if ($LASTEXITCODE -eq 0) {
        Write-Error "分支已存在，拒绝覆盖: $branch"
        exit 1
    }
    & git rev-parse --verify --quiet "$Base^{commit}" *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Error "基线引用不存在: $Base"
        exit 1
    }
    $baseCommit = (& git rev-parse --short "$Base^{commit}").Trim()
    & git worktree add -b $branch $worktreePath $Base
    if ($LASTEXITCODE -ne 0) {
        Write-Error "git worktree add 失败（退出码 $LASTEXITCODE）"
        exit 1
    }
    Write-Host "[OK] 已创建外部 AI 隔离工作区"
    Write-Host "  branch:  $branch"
    Write-Host "  base:    $Base ($baseCommit)"
    Write-Host "  worktree: $worktreePath"
    Write-Host "下一步: cd `"$worktreePath`"; 修改并提交后运行 Invoke-ExternalAiGate.ps1 -Worktree `"$worktreePath`""
    Write-Host "回滚:  git worktree remove `"$worktreePath`"; git branch -D $branch（仅在确认丢弃改动时由人执行）"
} finally {
    Pop-Location
}