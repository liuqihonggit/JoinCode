#!/usr/bin/env python3
"""清扫工作区 `.jcc/worktrees/` 下由子代理残留的临时 worktree 与 `worktree-agent-*` 分支（TASK346）。

默认只扫描并打印计划（dry-run），加 `--apply` 才真正执行：
  1. 前置判定（任一命中即跳过该目录）：
     - 不是 git worktree（缺少 `.git` 文件/目录）；
     - 名称不符合临时命名（`agent-*` / `wf-*` / `bridge-*` / `job-*`，与 WorktreeOptions.EphemeralPatterns 对齐）；
     - 有未提交更改（`git status --porcelain` 非空）；
     - 相对工作区 HEAD 有独有提交（`git rev-list --count HEAD --not <HEAD> > 0`），保留子代理成果；
     - 最近一次修改距今不足 `--older-than-minutes`（默认 0 = 不限）。
  2. 执行 `git worktree remove --force <dir>`，再 `git branch -D worktree-<目录名>`（存在才删），最后 `git worktree prune`。

用法：
  python scripts/Clean-AgentWorktrees.py                 # 只报告
  python scripts/Clean-AgentWorktrees.py --apply         # 真正清理
  python scripts/Clean-AgentWorktrees.py --apply --older-than-minutes 30 --repo D:/path/to/repo
"""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
import time
from pathlib import Path

EPHEMERAL_PATTERNS = (
    re.compile(r"^agent-[a-z0-9]{1,8}$", re.IGNORECASE),
    re.compile(r"^wf[_-]", re.IGNORECASE),
    re.compile(r"^bridge-", re.IGNORECASE),
    re.compile(r"^job-", re.IGNORECASE),
)


def run_git(repo: Path, *args: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["git", "-C", str(repo), *args],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )


def resolve_workspace(explicit: str | None) -> Path | None:
    start = Path(explicit).resolve() if explicit else Path.cwd().resolve()
    proc = run_git(start, "rev-parse", "--show-toplevel")
    if proc.returncode != 0 or not proc.stdout.strip():
        print(f"[FAIL] {start} 不在 git 工作区内: {proc.stderr.strip()}")
        return None
    return Path(proc.stdout.strip())


def resolve_head(workspace: Path) -> str | None:
    proc = run_git(workspace, "rev-parse", "HEAD")
    sha = proc.stdout.strip()
    return sha if proc.returncode == 0 and sha else None


def is_ephemeral(name: str) -> bool:
    return any(pattern.search(name) for pattern in EPHEMERAL_PATTERNS)


def skip_reason(entry: Path, head: str, older_than_minutes: float) -> str | None:
    if not (entry / ".git").exists():
        return "不是 worktree"
    if not is_ephemeral(entry.name):
        return "非临时命名"
    if older_than_minutes > 0:
        age_minutes = (time.time() - entry.stat().st_mtime) / 60.0
        if age_minutes < older_than_minutes:
            return f"未超过 {older_than_minutes:g} 分钟（{age_minutes:.1f} 分钟）"
    status = run_git(entry, "status", "--porcelain")
    if status.returncode == 0 and status.stdout.strip():
        return "有未提交更改"
    own = run_git(entry, "rev-list", "--count", "HEAD", "--not", head)
    if own.returncode != 0:
        return f"无法统计独有提交: {own.stderr.strip()}"
    if own.stdout.strip() != "0":
        return f"相对工作区 HEAD 有 {own.stdout.strip()} 个独有提交"
    return None


def branch_exists(workspace: Path, branch: str) -> bool:
    proc = run_git(workspace, "rev-parse", "--verify", f"refs/heads/{branch}")
    return proc.returncode == 0


def remove_worktree(workspace: Path, entry: Path, apply: bool) -> bool:
    branch = f"worktree-{entry.name}"
    if not apply:
        print(f"  [PLAN] git worktree remove --force {entry}")
        if branch_exists(workspace, branch):
            print(f"  [PLAN] git branch -D {branch}")
        return True
    removed = run_git(workspace, "worktree", "remove", "--force", str(entry))
    if removed.returncode != 0:
        print(f"  [FAIL] 移除失败 {entry}: {removed.stderr.strip()}")
        return False
    if branch_exists(workspace, branch):
        deleted = run_git(workspace, "branch", "-D", branch)
        if deleted.returncode != 0:
            print(f"  [WARN] 分支删除失败 {branch}: {deleted.stderr.strip()}")
        else:
            print(f"  [OK] 已删除 worktree + 分支: {entry.name}")
    else:
        print(f"  [OK] 已删除 worktree: {entry.name}")
    return True


def main() -> int:
    parser = argparse.ArgumentParser(description="清扫 .jcc/worktrees 下残留的子代理临时 worktree 与分支")
    parser.add_argument("--repo", help="工作区路径（默认当前目录所在的 git 工作区）")
    parser.add_argument("--apply", action="store_true", help="真正执行删除（默认只打印计划）")
    parser.add_argument("--older-than-minutes", type=float, default=0.0, help="只清理最后修改早于该分钟数的目录（默认 0）")
    args = parser.parse_args()

    workspace = resolve_workspace(args.repo)
    if workspace is None:
        return 1
    worktrees_dir = workspace / ".jcc" / "worktrees"
    if not worktrees_dir.is_dir():
        print(f"[OK] 无残留目录: {worktrees_dir}")
        return 0
    head = resolve_head(workspace)
    if head is None:
        print(f"[FAIL] 无法读取工作区 HEAD: {workspace}")
        return 1

    entries = sorted(p for p in worktrees_dir.iterdir() if p.is_dir())
    planned = 0
    failed = 0
    for entry in entries:
        reason = skip_reason(entry, head, args.older_than_minutes)
        if reason is not None:
            print(f"[KEEP] {entry.name}: {reason}")
            continue
        planned += 1
        if not remove_worktree(workspace, entry, args.apply):
            failed += 1

    if args.apply:
        prune = run_git(workspace, "worktree", "prune")
        print(f"[{'OK' if prune.returncode == 0 else 'WARN'}] git worktree prune")
    mode = "已清理" if args.apply else "待清理（dry-run，加 --apply 执行）"
    print(f"[SUMMARY] 工作区 {workspace}：{len(entries)} 个目录，{mode} {planned} 个" + (f"，失败 {failed} 个" if failed else ""))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
