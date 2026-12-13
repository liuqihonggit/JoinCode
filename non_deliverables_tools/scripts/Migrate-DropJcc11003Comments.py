#!/usr/bin/env python3
"""删除残留的 JCC11003 借口注释。

历史背景: 这些文件头曾写着「// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复」,
配套一个 [SuppressMessage]。规则现已在分析器内部消化两种合法模式, 抑制与注释
一同失去存在理由 — 留着注释等于留下「这里本来有例外」的误导。
"""

from __future__ import annotations

import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SKIP_DIRS = {"obj", "bin", ".xxx", ".git", "artifacts", ".nuget", "node_modules"}
PATTERN = re.compile(r"^\s*//\s*JCC11003 抑制")


def main() -> int:
    files = 0
    removed_total = 0
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in filenames:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(dirpath, name)
            with open(path, "rb") as probe:
                has_bom = probe.read(3) == b"\xef\xbb\xbf"
            with open(path, "r", encoding="utf-8-sig", newline="") as handle:
                text = handle.read()
            if "JCC11003" not in text:
                continue
            newline = "\r\n" if "\r\n" in text else "\n"
            lines = text.split(newline)
            kept = [line for line in lines if not PATTERN.match(line)]
            removed = len(lines) - len(kept)
            if removed == 0:
                continue
            with open(path, "w", encoding="utf-8-sig" if has_bom else "utf-8", newline="") as handle:
                handle.write(newline.join(kept))
            files += 1
            removed_total += removed
    print("清理文件 %d 个, 删除注释 %d 行" % (files, removed_total))
    return 0


if __name__ == "__main__":
    sys.exit(main())
