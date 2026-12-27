#!/usr/bin/env python3
"""静态隔离门禁：读写进程级全局计数器的测试必须归入同一 xUnit Collection。

根因（TASK374）：xUnit 默认按测试类并行；BackgroundEventMetrics 这类进程级静态计数器
被不同测试类同时递增时，before/after 差值断言会把别处的增量算进来，产生偶发 +1 失败
（RetryExhausted_IncrementsExhaustedMetric 曾 10 次 2 次 Expected 10 / Actual 11）。
重试与延时无法根除共享状态竞争，故以同一 Collection 串行化，本门禁防止回退。

判定口径：按测试工程（.csproj）分组，因为每个测试程序集是独立进程、静态字段不跨进程共享。
同一工程内若 ≥2 个测试类触及同一全局状态源，且其中存在 Snapshot 差值断言（before/after），
则这些类必须全部带同名 [Collection("...")]。

用法: python non_deliverables_tools/scripts/Verify-SharedMetricsIsolation.py
退出码: 0 全通过 / 1 发现未隔离或 Collection 名冲突。
"""
from __future__ import annotations

import os
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
SKIP_DIRS = {".git", ".jcc", ".xxx", ".nuget", "artifacts", "bin", "obj", "node_modules"}

# 进程级静态状态源 → 源码中用于识别引用的符号正则（新增全局计数器时在此登记）
SHARED_SOURCES = {
    "BackgroundEventMetrics": re.compile(r"\bBackgroundEventMetrics\b"),
}

# 只认顶层类：xUnit Collection 挂在顶层测试类上，嵌套辅助类不是独立的 Collection 宿主
CLASS_DECL = re.compile(
    r"^(?:(?:public|internal|private|protected|static|sealed|abstract|partial)\s+)+"
    r"class\s+([A-Za-z_][A-Za-z0-9_]*)"
)
COLLECTION_ATTR = re.compile(r'\[Collection\(\s*"([^"]+)"\s*\)\]')
SNAPSHOT_CALL = re.compile(r"\.Snapshot\s*\(")
DELTA_HINT = re.compile(r"\b(?:before|after)\b", re.I)


def is_test_path(rel: str) -> bool:
    parts = rel.split("/")
    # 本仓测试目录既有 test/、tests/，也有 hands_tool_handlers_tests/、NativeTui.Tests/ 这类后缀形式
    if any(p.lower() in ("test", "tests") or p.lower().endswith(("_test", "_tests", ".test", ".tests"))
           for p in parts[:-1]):
        return True
    return parts[-1].endswith(("Tests.cs", "Test.cs"))


def csproj_of(path: pathlib.Path, cache: dict[pathlib.Path, str]) -> str:
    for parent in path.parents:
        if parent in cache:
            return cache[parent]
        csprojs = list(parent.glob("*.csproj"))
        if csprojs:
            key = parent.relative_to(REPO).as_posix()
            cache[parent] = key
            return key
    return "(unknown)"


def parse_classes(lines: list[str]) -> list[dict]:
    starts = []
    for i, line in enumerate(lines):
        stripped = line.lstrip()
        if stripped.startswith(("//", "*", "/*")):
            continue
        m = CLASS_DECL.match(line)
        if m:
            starts.append((i, m.group(1)))
    classes = []
    for idx, (start, name) in enumerate(starts):
        end = starts[idx + 1][0] if idx + 1 < len(starts) else len(lines)
        segment = "\n".join(lines[start:end])
        # 前置特性：紧邻类声明上方，最多回溯 12 行，越过上一层闭合大括号即停
        prefix = []
        for line in reversed(lines[max(0, start - 12):start]):
            if line.strip() == "}" or CLASS_DECL.match(line):
                break
            prefix.append(line)
        leading = "\n".join(reversed(prefix))
        attr = COLLECTION_ATTR.search(leading)
        classes.append({
            "name": name,
            "line": start + 1,
            "segment": segment,
            "collection": attr.group(1) if attr else None,
            "delta": bool(SNAPSHOT_CALL.search(segment) and DELTA_HINT.search(segment)),
        })
    return classes


def main() -> int:
    by_asm: dict[str, list[dict]] = {}
    csproj_cache: dict[pathlib.Path, str] = {}
    scanned = 0

    # 用 os.walk 原地剪枝，避免 rglob 钻进 .jcc/worktrees 与 artifacts 的运行期副本
    needles = [name.encode("utf-8") for name in SHARED_SOURCES]
    candidates: list[tuple[pathlib.Path, str]] = []
    for dirpath, dirnames, filenames in os.walk(REPO):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for filename in filenames:
            if not filename.endswith(".cs"):
                continue
            path = pathlib.Path(dirpath) / filename
            rel = path.relative_to(REPO).as_posix()
            if not is_test_path(rel):
                continue
            scanned += 1
            try:
                raw = path.read_bytes()
            except OSError:
                continue
            if not any(needle in raw for needle in needles):
                continue
            candidates.append((path, rel))

    for path, rel in candidates:
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        asm = csproj_of(path, csproj_cache)
        for cls in parse_classes(text.splitlines()):
            cls["file"] = rel
            by_asm.setdefault(asm, []).append(cls)

    violations: list[str] = []
    for source, source_re in SHARED_SOURCES.items():
        for asm, classes in sorted(by_asm.items()):
            touching = [c for c in classes if source_re.search(c["segment"])]
            if len(touching) < 2 or not any(c["delta"] for c in touching):
                continue
            names = {c["collection"] for c in touching}
            if len(names) == 1 and None not in names:
                continue
            violations.append(
                f"共享状态隔离不足：{source} 在测试工程 {asm} 被 {len(touching)} 个类触及且存在 "
                f"Snapshot 差值断言，但 [Collection] 未统一："
            )
            for c in touching:
                tag = f'[Collection("{c["collection"]}")]' if c["collection"] else "缺少 [Collection]"
                violations.append(f"  {c['file']}:{c['line']}  {c['name']}  {tag}")
            violations.append(
                f"  修复：为上述类添加相同的 [Collection(\"{source}\")]，"
                f"并在该测试工程定义 [CollectionDefinition(\"{source}\")]。"
            )

    if violations:
        print("\n".join(violations))
        print(f"门禁失败：{len(violations)} 行诊断")
        return 1
    print(f"共享状态隔离门禁通过：扫描 {scanned} 个测试源文件，{len(SHARED_SOURCES)} 个全局状态源均已隔离")
    return 0


if __name__ == "__main__":
    sys.exit(main())
