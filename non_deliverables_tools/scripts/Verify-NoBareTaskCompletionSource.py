#!/usr/bin/env python3
"""JCC 门禁：生产代码禁止裸 TaskCompletionSource（ADR 0197）。

裸构造（未带 TaskCreationOptions.RunContinuationsAsynchronously）会在 SetResult
的调用栈上同步内联执行等待者续体 —— Actor/邮箱场景下会劫持消费线程（FIX006 实证：
PluginManager 启动链内联导致插件 Ask 固定 10s 超时）。规则：统一 TcsFactory.Create，
无法引用 utils 的工程用显式 RA option。

扫描范围：modules/ 下生产 C# 源文件（排除 *_tests/、tests/、生成器、构建产物）。
测试代码不强制（ADR 0197 D4）。

用法:
    python non_deliverables_tools/scripts/Verify-NoBareTaskCompletionSource.py
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

SKIP_DIRS = {
    ".git",
    ".qoder",
    ".vs",
    ".xxx",
    "artifacts",
    "bin",
    "node_modules",
    "obj",
    "generators",
    "non_deliverables_tools",
}

BARE = re.compile(r"new TaskCompletionSource")

violations: list[str] = []

for path in sorted(ROOT.joinpath("modules").rglob("*.cs")):
    parts = set(path.relative_to(ROOT).parts)
    if parts & SKIP_DIRS:
        continue
    rel = path.relative_to(ROOT).as_posix()
    if "_tests/" in rel or "/tests/" in rel or "/guard/" in rel:
        continue
    try:
        text = path.read_text(encoding="utf-8")
    except Exception:
        continue
    lines = text.splitlines()
    for idx, line in enumerate(lines, start=1):
        if not BARE.search(line):
            continue
        window = "\n".join(lines[idx - 1:idx + 2])
        if "RunContinuationsAsynchronously" in window:
            continue
        violations.append(f"{rel}:{idx}: {line.strip()[:110]}")

if violations:
    print(f"[FAIL] 裸 TaskCompletionSource {len(violations)} 处（ADR 0197：改用 TcsFactory.Create 或显式 RA option）")
    for v in violations:
        print("  " + v)
    sys.exit(1)

print("[OK] 生产代码 0 处裸 TaskCompletionSource")
