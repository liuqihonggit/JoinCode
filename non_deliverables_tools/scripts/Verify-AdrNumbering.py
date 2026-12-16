#!/usr/bin/env python3
"""ADR 编号唯一性门禁 — 新 ADR 从 0193 起单一递增，禁止并发 PR 复用同一编号。

历史重号已冻结在 FROZEN 集合；新增重号直接失败，要求后合并的 PR 重编号。
"""
from __future__ import annotations

from collections import defaultdict
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
SCAN_DIRS = (ROOT / "docs/implemented/adr", ROOT / "docs/proposed/adr")

# 2026-12-16 之前已存在的历史重号（目录+文件名是唯一可靠键，见 docs/README.md）
FROZEN = {
    "0138", "0139", "0141", "0146", "0147", "0149",
    "0155", "0156", "0161", "0164", "0171", "0173",
}


def main() -> int:
    by_number: dict[str, list[str]] = defaultdict(list)
    for base in SCAN_DIRS:
        for path in base.glob("*/*.md"):
            prefix = path.stem.split("-", 1)[0]
            if prefix.isdigit():
                by_number[prefix].append(str(path.relative_to(ROOT)))

    duplicates = {number: paths for number, paths in by_number.items() if len(paths) > 1}
    unexpected = {number: paths for number, paths in duplicates.items() if number not in FROZEN}

    total = sum(len(paths) for paths in by_number.values())
    if unexpected:
        print("[FAIL] ADR 编号门禁发现新增重号：")
        for number in sorted(unexpected):
            print(f"  - {number}:")
            for path in sorted(unexpected[number]):
                print(f"      {path}")
        print("请把后合并的 ADR 重编号为当前最大号 + 1，并同步文档引用。")
        return 1

    print(f"[OK] ADR 编号门禁通过：{total} 个 ADR，历史重号 {len(duplicates)} 组（冻结基线 {len(FROZEN)} 组）")
    return 0


if __name__ == "__main__":
    sys.exit(main())