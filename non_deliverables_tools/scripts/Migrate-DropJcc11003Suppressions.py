#!/usr/bin/env python3
"""一次性迁移: 删除全部 JCC11003 的 SuppressMessage 豁免。

规则现已自行识别两种合法模式(null! 实参 / 断言守卫后提取), 因此任何
JCC11003 的 SuppressMessage 都不再有存在理由。保留它等于保留一个
「规则说禁止、代码说我例外」的分裂状态。
"""

from __future__ import annotations

import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SKIP_DIRS = {"obj", "bin", ".xxx", ".git", "artifacts", ".nuget", "node_modules"}

ATTR_OPEN = re.compile(r"\[\s*SuppressMessage\s*\(.*JCC11003")
USING_ATTR = "using System.Diagnostics.CodeAnalysis;"
SUPPRESS_ANY = re.compile(r"\[\s*SuppressMessage")


def candidate_files():
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in filenames:
            if name.endswith(".cs"):
                yield os.path.join(dirpath, name)


def strip_attributes(lines):
    """删除 JCC11003 的 SuppressMessage 属性(支持跨行, 按括号配对)。"""
    out = []
    removed = 0
    i = 0
    while i < len(lines):
        line = lines[i]
        if ATTR_OPEN.search(line):
            depth = 0
            j = i
            while j < len(lines):
                depth += lines[j].count("[") - lines[j].count("]")
                j += 1
                if depth <= 0:
                    break
            removed += 1
            i = j
            continue
        out.append(line)
        i += 1
    return out, removed


def main() -> int:
    total_files = 0
    total_attrs = 0
    touched = []
    for path in candidate_files():
        with open(path, "r", encoding="utf-8-sig", newline="") as handle:
            text = handle.read()
        if "JCC11003" not in text:
            continue
        newline = "\r\n" if "\r\n" in text else "\n"
        had_bom = path and open(path, "rb").read(3) == b"\xef\xbb\xbf"
        lines = text.split(newline)
        new_lines, removed = strip_attributes(lines)
        if removed == 0:
            continue
        body = newline.join(new_lines)
        if USING_ATTR in body and not SUPPRESS_ANY.search(body):
            body = newline.join(l for l in body.split(newline) if l.strip() != USING_ATTR)
        with open(path, "w", encoding="utf-8-sig" if had_bom else "utf-8", newline="") as handle:
            handle.write(body)
        total_files += 1
        total_attrs += removed
        touched.append((path, removed))

    touched.sort(key=lambda p: -p[1])
    for path, removed in touched[:10]:
        print(f"  {removed:4d}  {os.path.relpath(path, ROOT)}")
    print(f"文件数 {total_files}  删除属性 {total_attrs}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
