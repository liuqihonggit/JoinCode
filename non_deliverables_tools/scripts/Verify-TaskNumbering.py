#!/usr/bin/env python3
"""TASK 编号唯一性门禁 — 防止任务文档重号复发。

背景（2026-12-15 编号冲突修复）：
  历史上有两条并行编号线（真实用户走查批次 / 架构与迁移主线任务）各自递增，
  导致 `docs/implemented/task/` 与 `docs/proposed/task/` 出现同号多文件
  （例：TASK236 同时是走查第三十批、删除作业状态机、参数目录下沉）。

  本次统一口径：
    - 12 月活跃段（TASK152+）全仓编号唯一，作为强约束；
    - 11 月及更早的归档提案（TASK151 及以前）存在 32 组历史存量重号，
      其编号已被历史总账/归档 ADR/旧提交消息引用，不再回溯改写，列入基线冻结；
    - 基线只减不增：基线内编号一旦变为唯一即视为收口（可删基线项），
      任何新出现的重号（或基线外重号）一律 FAIL。

规则:
  1. 文件名 `TASK<3位>-*.md` 的编号全仓（implemented + proposed）唯一；
  2. TASK152+ 的任务文档首行必须带 `# TASK<同号>` 标题，防止改文件名漏改标题；
  3. 基线集合内的编号若已不再重复，仅提示并可清理（不判红）。

用法:
  python non_deliverables_tools/scripts/Verify-TaskNumbering.py
  python non_deliverables_tools/scripts/Verify-TaskNumbering.py --json
退出码: 0 通过 / 1 存在新增重号或标题漂移。
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
TASK_DIRS = [
    REPO / "docs/implemented/task",
    REPO / "docs/proposed/task",
]

# 11 月及以前的归档提案与既有任务同号（历史存量，冻结不改；只减不增）。
HISTORICAL_DUPLICATES = {
    "053", "058", "059", "060", "062", "065", "066", "069",
    "071", "072", "073", "075", "077", "078", "079", "081",
    "102", "103", "104", "105", "106", "107", "108", "109",
    "128", "132", "135", "136", "137", "139", "142", "151",
}
UNIQUE_FROM = 152  # 12 月起活跃段：编号必须全仓唯一且标题与文件名一致

FILE_RE = re.compile(r"^TASK(\d{3})-.+\.md$")


def main() -> None:
    by_num: dict[str, list[pathlib.Path]] = {}
    for base in TASK_DIRS:
        if not base.is_dir():
            continue
        for f in sorted(base.iterdir()):
            if not f.is_file():
                continue
            m = FILE_RE.match(f.name)
            if m:
                by_num.setdefault(m.group(1), []).append(f)

    errors: list[str] = []
    frozen: list[str] = []
    for num in sorted(by_num):
        files = by_num[num]
        if len(files) > 1:
            if num in HISTORICAL_DUPLICATES:
                frozen.append(num)
            else:
                others = ", ".join(str(f.relative_to(REPO)).replace("\\", "/") for f in files)
                errors.append(f"TASK{num} 编号重复（{len(files)} 个文件）：{others}")

    # 基线只减不增：基线内已唯一者提示收口，不判红
    resolved = sorted(HISTORICAL_DUPLICATES - set(frozen))

    # TASK152+ 标题与文件名一致
    for num in sorted(by_num):
        if int(num) < UNIQUE_FROM:
            continue
        for f in by_num[num]:
            first = f.open(encoding="utf-8", errors="replace").readline().strip()
            if not re.search(r"^#\s*TASK%s\b" % num, first):
                errors.append(f"标题编号缺失/不一致：{f.relative_to(REPO)}（首行：{first[:60]}）")

    if errors:
        print(f"[FAIL] 任务编号门禁发现 {len(errors)} 处问题：")
        for line in errors[:25]:
            print(f"  - {line}")
        if len(errors) > 25:
            print(f"  ... 其余 {len(errors) - 25} 条省略")
        sys.exit(1)

    total = sum(len(v) for v in by_num.values())
    if "--json" in sys.argv:
        print(json.dumps({
            "ok": True,
            "tasks": total,
            "historicalDuplicateGroups": len(frozen),
            "resolvedBaseline": resolved,
        }, ensure_ascii=False))
    else:
        print(
            f"[OK] 任务编号门禁通过：{total} 份任务文档，TASK{UNIQUE_FROM}+ 编号唯一且标题一致；"
            f"历史归档重号基线冻结 {len(frozen)} 组（TASK151 及以前）"
        )
        if resolved:
            print(f"  [信息] 基线中已收口可清理：{', '.join('TASK' + x for x in resolved)}")


if __name__ == "__main__":
    main()
