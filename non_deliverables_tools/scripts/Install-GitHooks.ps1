#Requires -Version 5.1
<#
.SYNOPSIS
    安装仓库级 git hooks（post-checkout 上游自动修复 + pre-commit 行尾门禁）。

.DESCRIPTION
    把 non_deliverables_tools/git-hooks/ 下的 hook 复制到 git common dir 的 hooks 目录
    （所有 worktree 共享）。hook 脚本本身不在 .git 里追踪，源头始终是仓库内的
    non_deliverables_tools/git-hooks/；新克隆/新 worktree 执行本脚本一次即可。
    可重复执行；同名 hook 内容不同时先备份到 .xxx/ 再覆盖。

.EXAMPLE
    pwsh non_deliverables_tools/scripts/Install-GitHooks.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = (git -C $PSScriptRoot rev-parse --show-toplevel 2>$null)
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($repoRoot)) {
    throw "无法定位仓库根目录: $PSScriptRoot"
}
$repoRoot = $repoRoot.Trim()

$commonDir = (git -C $repoRoot rev-parse --git-common-dir 2>$null).Trim()
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($commonDir)) {
    throw '无法定位 git common dir'
}
if (-not [System.IO.Path]::IsPathRooted($commonDir)) {
    $commonDir = Join-Path $repoRoot $commonDir
}

$sourceDir = Join-Path $repoRoot 'non_deliverables_tools/git-hooks'
$hooksDir = Join-Path $commonDir 'hooks'
if (-not (Test-Path -LiteralPath $hooksDir)) {
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
}

$installed = 0
foreach ($source in Get-ChildItem -LiteralPath $sourceDir -File) {
    $target = Join-Path $hooksDir $source.Name
    if (Test-Path -LiteralPath $target) {
        $existing = Get-Content -Raw -LiteralPath $target
        $incoming = Get-Content -Raw -LiteralPath $source.FullName
        if ($existing -ne $incoming) {
            $backupDir = Join-Path $repoRoot '.xxx'
            New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
            $stamp = Get-Date -Format 'yyyyMMddHHmmss'
            Copy-Item -LiteralPath $target -Destination (Join-Path $backupDir "$($source.Name).$stamp.del") -Force
        }
    }
    Copy-Item -LiteralPath $source.FullName -Destination $target -Force
    Write-Host "已安装: $target"
    $installed++
}

if ($installed -eq 0) {
    Write-Host '没有可安装的 hook。'
}
