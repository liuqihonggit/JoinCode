#!/usr/bin/env python3
"""原子文件写入门禁：租约 + 临时文件 + rename 只允许存在于 AtomicFile.cs。

背景（TASK161）：该模式原先在 FileWriter / FileEditor / ThrottledFileService
各复制一份，共 9 处租约获取点。TASK160 的 Delete 自锁就是「改了一份、漏了一份」
造成的：外层持锁后又调用同样加锁的文件服务。把实现收口到单一类型后，
新增副本必须被 CI 拦下，否则自锁会以同样的方式长回来。

TASK162 起租约入口只有 NamedMutexMailboxLock / MultiLease（FileLockService、
BatchLock 已删除），门禁同时认这两个名字，防止换个类型名就绕过。

检查规则：
  1. io/services/file_ops 下除 AtomicFile.cs 外，不得出现租约获取调用；
  2. 同一目录下除 AtomicFile.cs 外，不得同时出现 ".tmp" 与 MoveFile(（复制粘贴的原子写）；
  3. AtomicFile.cs 自身必须仍包含上述两段逻辑（防止有人把实现整体删空后门禁变绿）。

用法: python non_deliverables_tools/scripts/Verify-AtomicFileSingleWriter.py
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

TARGET_DIR = "modules/abstractions/infrastructure/io/services/file_ops"
OWNER = "AtomicFile.cs"

ACQUIRE_RE = re.compile(
    r"\b(?:NamedMutexMailboxLock|MultiLease|FileLockService)\.Acquire(?:Batch)?Async\s*\("
)
MOVE_RE = re.compile(r"\bMoveFile\s*\(")
TEMP_SUFFIX_RE = re.compile(r'"\.tmp"|\.tmp"')


def is_comment(line: str) -> bool:
    stripped = line.lstrip()
    return stripped.startswith("//") or stripped.startswith("*") or stripped.startswith("/*")


def scan(path: Path) -> tuple[int, bool]:
    acquires = 0
    has_temp_and_move = False
    sees_temp = False
    sees_move = False
    for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
        if is_comment(line):
            continue
        acquires += len(ACQUIRE_RE.findall(line))
        sees_temp = sees_temp or bool(TEMP_SUFFIX_RE.search(line))
        sees_move = sees_move or bool(MOVE_RE.search(line))
    has_temp_and_move = sees_temp and sees_move
    return acquires, has_temp_and_move


def main() -> int:
    repo_root = Path(__file__).resolve().parents[2]
    target = repo_root / TARGET_DIR
    if not target.is_dir():
        print(f"找不到目录: {target}", file=sys.stderr)
        return 1

    failures: list[str] = []
    owner_acquires = 0
    owner_atomic = False

    for path in sorted(target.glob("*.cs")):
        acquires, atomic = scan(path)
        rel = path.relative_to(repo_root).as_posix()
        if path.name == OWNER:
            owner_acquires = acquires
            owner_atomic = atomic
            continue
        if acquires:
            failures.append(f"{rel}: 直接获取文件租约 {acquires} 处 — 必须走 AtomicFile")
        if atomic:
            failures.append(f"{rel}: 自行实现 .tmp + MoveFile 原子写 — 必须走 AtomicFile")

    if owner_acquires == 0 or not owner_atomic:
        failures.append(f"{TARGET_DIR}/{OWNER}: 未找到租约或原子替换实现，门禁不得被架空")

    if failures:
        print("TASK161 原子文件写入门禁失败:", file=sys.stderr)
        for failure in failures:
            print(f"  - {failure}", file=sys.stderr)
        return 1

    print(f"TASK161 原子文件写入门禁通过: 租约获取点仅存在于 {OWNER}（{owner_acquires} 处）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
