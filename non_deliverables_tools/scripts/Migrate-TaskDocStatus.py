#!/usr/bin/env python3
"""
存量任务文档状态块迁移器（一次性工具，可安全复跑）

用途：
  给 docs/proposed/task/*.md 补上 Check-TaskDocStatus.py 所需的 TASK-STATUS 机器可读块。
  棘轮原则：已带块的跳过；本次改动过的文档会被 CI 强制要求有块，所以要全量补齐存量。

保守映射（不引入虚假信息）：
  - 文档顶部已有明确"implemented/已实现/已实施/已闭合/completed/全部落地"→ status: implemented
  - 已有"in_progress/实施中/调研中/待办/proposed" → status: in_progress（或 proposed）
  - 状态模糊/无状态行 → status: in_progress + evidence 留空（门禁不会判 FAIL，只做反向检测）
  - evidence 只填 git log 中**以 (#N) 结尾的精确合并 PR**，且 PR 标题含该 TASK 号；
    避免把"引用 TASK 号"的提交当成该任务的完成证据。

用法：
  python3 Migrate-TaskDocStatus.py --dry-run     # 预览不写盘
  python3 Migrate-TaskDocStatus.py               # 实际迁移
"""

from __future__ import annotations

import argparse
import re
from pathlib import Path

TASK_DIR = Path("docs/proposed/task")
BLOCK_RE = re.compile(r"<!--\s*TASK-STATUS.*?-->", re.S)
STATUS_LINE_RE = re.compile(r"^>\s*状态[:：]\s*(.+)$", re.MULTILINE)
DONE_MARKERS = ("implemented", "completed", "已实现", "已完成", "已实施", "已闭合", "全部落地", "全部闭合", "全部修复")
UNDONE_MARKERS = ("in_progress", "in-progress", "实施中", "调研中", "待实施", "待办", "proposed", "未开始")
PR_RE = re.compile(r"PR#?(\d+)", re.I)
MERGE_TAIL_RE = re.compile(r"\(#(\d+)\)$")
DONE_COMMIT_RE = re.compile(r"^(feat|fix)(?:\([^)]*\))?:\s*.{0,24}?TASK(\d{3})", re.I)


def git_log() -> str:
    import subprocess
    p = subprocess.run(["git", "log", "--format=%s"], capture_output=True, text=True,
                       encoding="utf-8", errors="replace")
    return p.stdout if p.returncode == 0 else ""


def evidence_for(task_no: str, log: str) -> list[str]:
    prs: set[str] = set()
    for line in log.splitlines():
        m = DONE_COMMIT_RE.match(line)
        tail = MERGE_TAIL_RE.search(line)
        if m and m.group(2) == task_no and tail:
            prs.add(tail.group(1))
    return sorted(prs)


def classify(text: str) -> tuple[str, str]:
    m = STATUS_LINE_RE.search(text)
    if not m:
        return "in_progress", "(无状态行；保守设为进行中)"
    line = m.group(1).strip().lower()
    if any(w in line for w in DONE_MARKERS):
        return "implemented", line
    if any(w in line for w in UNDONE_MARKERS):
        return "undone-placeholder", line
    return "in_progress", line


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    log = git_log()
    migrated = skipped = 0
    for path in sorted(TASK_DIR.glob("*.md")):
        text = path.read_text(encoding="utf-8", errors="replace")
        if BLOCK_RE.search(text):
            skipped += 1
            continue
        tm = re.match(r"TASK(\d{3})", path.name)
        task_no = tm.group(1) if tm else ""
        status, reason = classify(text)
        found_prs = evidence_for(task_no, log) if task_no else []

        # 判定优先级：文档显式"实施中/调研中" > git 完成证据 > 文档声称完成 > 默认保守。
        # 理由：TASK104 这类"Phase 1 实施中"虽已有 feat PR，但任务整体未完成；
        # 若盲目按 PR 标 implemented 就是虚标。保留 in_progress 后门禁 R5 会报警，
        # 提示人来裁决——这正是"机器发现问题、人做判断"的正确分工。
        explicit_undone = status == "undone-placeholder"
        if explicit_undone:
            status = "proposed" if "proposed" in reason.lower() else "in_progress"
        elif found_prs:
            # 无状态行 / 状态模糊但有明确完成 PR（如 TASK181/PR#879）→ 以 git 证据为准
            status = "implemented"
        elif status == "implemented":
            status, reason = "in_progress", "声称完成但无精确合并 PR 证据，降级保守（避免虚标）"

        evidence = ",".join("PR#" + p for p in found_prs) if status == "implemented" else ""
        date = "2026-12-06"
        block = f"<!-- TASK-STATUS\nstatus: {status}\nevidence: {evidence}\nupdated: {date}\n-->\n\n"

        if args.dry_run:
            print(f"[DRY] {path.name}: status={status} evidence={evidence or '(none)'} ← {reason[:60]}")
        else:
            # 插到 H1 标题之后（若第一行不是 H1，则插到最前）
            lines = text.splitlines(keepends=True)
            idx = 1 if lines and lines[0].startswith("# ") else 0
            lines.insert(idx, block)
            path.write_text("".join(lines), encoding="utf-8")
            print(f"[OK] {path.name}: status={status} evidence={evidence or '(none)'}")
        migrated += 1
    print(f"迁移 {migrated} 份，跳过（已有块）{skipped} 份")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
