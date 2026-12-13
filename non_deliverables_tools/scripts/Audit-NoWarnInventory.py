#!/usr/bin/env python3
"""采集全仓 csproj / props 里的 NoWarn 配置，输出结构化清单（迁移与门禁共用）。

为什么要写成脚本而不是 grep：NoWarn 有三种写法（单行追加、多值追加、字符串手术 Replace），
grep 会把 Replace 里的码也算进去，导致「以为关了 1745 处」这种误判（ADR 0209 教训）。
"""

from __future__ import annotations

import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SKIP_DIRS = {".git", ".xxx", "obj", "bin", "artifacts", ".vs", "node_modules", ".nuget"}
PROJECT_SUFFIXES = (".csproj", ".props", ".targets")

# 匹配 <NoWarn>...</NoWarn>，可能是多行
NOWARN_RE = re.compile(r"<NoWarn>(.*?)</NoWarn>", re.DOTALL)
# 从值里抠出裸代码：CS8602 / JCC11003 / NU5104 / IL2026 / VSTHRD002 / xUnit1051 / NETSDK1210 / RS2007
CODE_RE = re.compile(r"\b(?:CS|JCC|NU|IL|VSTHRD|RS|IDE|CA|NETSDK|xUnit)\d+[A-Za-z]*\b")

# NuGet restore 阶段产生的码：它们由 restore 的 targets 报告，而 restore **不导入**
# Directory.Build.targets，所以写在那里等于没写。这类码必须留在 csproj / props。
RESTORE_PREFIXES = ("NU",)


def is_restore_code(code: str) -> bool:
    return code.startswith(RESTORE_PREFIXES)


def iter_files():
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in filenames:
            if name.endswith(PROJECT_SUFFIXES):
                yield os.path.join(dirpath, name)


def rel(path: str) -> str:
    return os.path.relpath(path, ROOT).replace("\\", "/")


def main() -> int:
    records = []
    for path in iter_files():
        try:
            with open(path, "r", encoding="utf-8-sig", errors="replace") as handle:
                text = handle.read()
        except OSError:
            continue
        if "NoWarn" not in text:
            continue
        for match in NOWARN_RE.finditer(text):
            value = match.group(1).strip()
            has_surgery = "Replace(" in value
            codes = sorted(set(CODE_RE.findall(value)))
            if not codes and not has_surgery:
                continue
            line = text[: match.start()].count("\n") + 1
            records.append(
                {
                    "file": rel(path),
                    "line": line,
                    "raw": " ".join(value.split()),
                    "codes": codes,
                    "surgery": has_surgery,
                    "restore_stage": any(is_restore_code(c) for c in codes),
                }
            )

    target = os.path.join(ROOT, "non_deliverables_tools", "scripts", "_nowarn_inventory.json")
    with open(target, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(records, handle, ensure_ascii=False, indent=2)

    print(f"共 {len(records)} 条 NoWarn 记录，写入 {rel(target)}")
    print(f"  含字符串手术: {sum(1 for r in records if r['surgery'])}")
    print(f"  含 restore 阶段码(NU*): {sum(1 for r in records if r['restore_stage'])}")
    print(f"  仅 build 阶段码: {sum(1 for r in records if not r['restore_stage'] and not r['surgery'])}")

    if "--print" in sys.argv:
        for rec in records:
            flag = "SURGERY" if rec["surgery"] else ("RESTORE" if rec["restore_stage"] else "BUILD")
            print(f"  [{flag}] {rec['file']}:{rec['line']}  {';'.join(rec['codes'])}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
