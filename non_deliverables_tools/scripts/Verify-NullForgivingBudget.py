#!/usr/bin/env python3
"""JCC11003 门禁：null-forgiving `!` 生产代码零容忍 + 测试代码存量只减不增。

背景（ADR 0209）：全仓曾有 1745 处 `[SuppressMessage("AotSafety","JCC11003",...)]`
和 540 行「JCC11003 抑制」借口注释，散落在 500 多个测试文件里 —— 典型的
「东一块西一块的豁免」。清理后改为一条策略：规则自身识别三种合法模式
（见 NullForgivingOperatorRule），生产代码 error，测试代码 observation。

本脚本守护这条策略，不依赖编译器：
- 生产代码出现任何 `!` -> 失败（必须为 0）
- 测试代码某文件计数超过基线 -> 失败（不许新增）
- 计数低于基线但基线未同步 -> 失败（保持基线诚实，运行 --write-baseline）
- 基线条目已归零 -> 失败（删除僵尸条目，避免长期豁免沉淀）

用法:
    python non_deliverables_tools/scripts/Verify-NullForgivingBudget.py
    python non_deliverables_tools/scripts/Verify-NullForgivingBudget.py --write-baseline
"""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BASELINE = ROOT / "non_deliverables_tools" / "null_gate" / "null-forgiving-baseline.txt"

SKIP_DIRS = {".git", ".jcc", ".nuget", ".vs", ".xxx", ".codeartsdoer", "artifacts", "bin", "node_modules", "obj",
             "modules/generators", "non_deliverables_tools"}

# 与 .editorconfig 中 JCC11003 的测试作用域保持一致，改一处必须改另一处。
TEST_PATTERNS = (
    re.compile(r"(^|/)test/"),
    re.compile(r"(^|/)[^/]*_tests?/"),
    re.compile(r"(^|/)[^/]*\.tests/"),
    re.compile(r"(^|/)tests/"),
    re.compile(r"(^|/)benchmarks/"),
)


def is_test_path(rel: str) -> bool:
    return any(p.search(rel) for p in TEST_PATTERNS)


EXCLUSION_MARKERS = (
    "<ExcludeJccAnalyzers>true",
    "<EnforceExtendedAnalyzerRules>true",
)
_exclusion_cache: dict[str, bool] = {}


def analyzer_excluded(rel: str) -> bool:
    """复用仓库既有的分析器作用域开关：项目自身或任一上级 Directory.Build.props 声明排除。"""
    directory = (ROOT / rel).parent
    key = directory.as_posix()
    if key in _exclusion_cache:
        return _exclusion_cache[key]
    excluded = False
    current = directory
    while True:
        candidates = list(current.glob("*.csproj")) + [current / "Directory.Build.props"]
        for candidate in candidates:
            if not candidate.is_file():
                continue
            try:
                text = candidate.read_text(encoding="utf-8-sig", errors="replace")
            except OSError:
                continue
            flat = text.replace(" ", "").replace("\t", "")
            if any(marker.replace(" ", "") in flat for marker in EXCLUSION_MARKERS):
                excluded = True
                break
        if excluded or current == ROOT:
            break
        current = current.parent
    _exclusion_cache[key] = excluded
    return excluded


def _string_prefix(text: str, i: int) -> tuple[int, bool, bool] | None:
    """识别 i 处的字符串起始，返回 (正文起点, 是否逐字, 是否插值)；不是字符串返回 None。"""
    n = len(text)
    j = i
    verbatim = interp = False
    while j < n and text[j] in "@$":
        if text[j] == "@":
            verbatim = True
        else:
            interp = True
        j += 1
        if j - i > 2:
            return None
    if j >= n or text[j] != '"':
        return None
    if j > i and not (verbatim or interp):
        return None
    return j + 1, verbatim, interp


def strip_noise(text: str) -> str:
    """把字符串字面量与注释抹成空白（保留换行与偏移），插值洞内的代码按代码处理。"""
    out = list(text)
    i, n = 0, len(text)

    def blank(start: int, end: int) -> None:
        for k in range(start, min(end, n)):
            if out[k] != "\n":
                out[k] = " "

    while i < n:
        c = text[i]
        if c == "/" and i + 1 < n and text[i + 1] == "/":
            end = text.find("\n", i)
            end = n if end < 0 else end
            blank(i, end)
            i = end
            continue
        if c == "/" and i + 1 < n and text[i + 1] == "*":
            end = text.find("*/", i + 2)
            end = n if end < 0 else end + 2
            blank(i, end)
            i = end
            continue

        prefix = _string_prefix(text, i)
        if prefix is None:
            i += 1
            continue

        body, verbatim, interp = prefix
        quote_end = body
        if not interp:
            while quote_end < n:
                ch = text[quote_end]
                if verbatim and ch == '"' and quote_end + 1 < n and text[quote_end + 1] == '"':
                    quote_end += 2
                    continue
                if not verbatim and ch == "\\":
                    quote_end += 2
                    continue
                if ch == '"':
                    quote_end += 1
                    break
                if ch == "\n":
                    quote_end += 1
                    break
                quote_end += 1
            blank(i, quote_end)
            i = quote_end
            continue

        # 插值字符串：字面部分抹空，{...} 洞内按代码继续扫描
        blank(i, body)
        k = body
        if not verbatim and body < n and text[body] == '"' and text.startswith('"""', body):
            # 原始插值字符串：整体按字面处理，洞内同样保留
            pass
        while k < n:
            ch = text[k]
            if ch == "{" and k + 1 < n and text[k + 1] == "{":
                blank(k, k + 2)
                k += 2
                continue
            if ch == "}" and k + 1 < n and text[k + 1] == "}":
                blank(k, k + 2)
                k += 2
                continue
            if ch == "{":
                depth = 1
                k += 1
                while k < n and depth > 0:
                    if text[k] == "{":
                        depth += 1
                    elif text[k] == "}":
                        depth -= 1
                        if depth == 0:
                            break
                    elif text[k] == '"':
                        inner = _string_prefix(text, k)
                        if inner is not None:
                            k = inner[0]
                            continue
                    k += 1
                k += 1
                continue
            if ch == '"' and not (verbatim and k + 1 < n and text[k + 1] == '"'):
                k += 1
                break
            if verbatim and ch == '"' and k + 1 < n and text[k + 1] == '"':
                blank(k, k + 2)
                k += 2
                continue
            blank(k, k + 1)
            k += 1
        i = k
    return "".join(out)


FORGIVING = re.compile(r"(?:\b(?:null|default)\s*!|[A-Za-z0-9_\)\]\>]!)(?=[ \t]*[\.\),;?\]])")
NULLISH_ARG = re.compile(r"\b(?:null|default)\s*!")
ASSERT_MARKERS = (
    ".NotBeNull()", ".NotBeNull(", ".NotBeNullOrEmpty()", ".NotBeNullOrWhiteSpace()",
    "Assert.NotNull(", "Assert.IsType<", "Assert.IsAssignableFrom<", "Assert.Single(",
)
FIELD_DECL = re.compile(r"^\s*(?:private|protected|public|internal)\b.*=\s*null!\s*;", re.M)
OPERAND_RE = re.compile(r"([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)\s*$")


def is_analyzer_allowed(clean: str, line_offsets: list[int], idx: int,
                        line_start: int, line_text: str, match: re.Match) -> bool:
    """与 JCC11003 分析器同口径，识别它自动放行的三种模式，避免门禁假阳性。"""
    offset = match.start() - line_start
    token = match.group(0)
    # 模式① / ③: null!/default! 实参、赋值右值、强转操作数，或字段延迟初始化。
    if NULLISH_ARG.search(token):
        before = line_text[:offset].rstrip()
        if not before and idx > 0:
            before = clean[line_offsets[idx - 1]:line_start].rstrip()
        if before.endswith(("(", ",", "[", "=>", "return")):
            return True
        if before.endswith("="):
            return bool(FIELD_DECL.search(line_text))
        return False
    # 模式②: 前 5 行内有同一表达式的非空断言，或 out var + 布尔断言。
    prefix = line_text[max(0, offset - 80):offset]
    expr = OPERAND_RE.search(prefix)
    if expr is None:
        return False
    operand = expr.group(1)
    lo = max(0, idx - 5)
    prev_lines = clean[line_offsets[lo]:line_start].rstrip().splitlines()
    saw_out = saw_bool = False
    for stmt in reversed(prev_lines):
        compact = stmt.replace(" ", "")
        if (operand + "=") in compact:
            return False
        if operand in stmt and any(marker in stmt for marker in ASSERT_MARKERS):
            return True
        if ("outvar" + operand) in compact:
            saw_out = True
        if ".BeTrue(" in stmt or "Assert.True(" in stmt:
            saw_bool = True
        if saw_out and saw_bool:
            return True
    return False


def collect() -> dict[str, list[int]]:
    counts: dict[str, list[int]] = {}
    for path in ROOT.rglob("*.cs"):
        rel = path.relative_to(ROOT).as_posix()
        if any(part in SKIP_DIRS for part in rel.split("/")):
            continue
        if analyzer_excluded(rel):
            continue
        try:
            raw = path.read_bytes()
        except OSError:
            continue
        text = raw.decode("utf-8-sig", errors="replace")
        clean = strip_noise(text)
        line_offsets = [0]
        for idx, ch in enumerate(clean):
            if ch == "\n":
                line_offsets.append(idx + 1)
        lines = []
        for match in FORGIVING.finditer(clean):
            start = match.start()
            # 二分定位所在行
            lo, hi = 0, len(line_offsets) - 1
            while lo < hi:
                mid = (lo + hi + 1) // 2
                if line_offsets[mid] <= start:
                    lo = mid
                else:
                    hi = mid - 1
            line_start = line_offsets[lo]
            line_end = clean.find("\n", start)
            line_text = clean[line_start:len(clean) if line_end < 0 else line_end]
            if is_analyzer_allowed(clean, line_offsets, lo, line_start, line_text, match):
                continue
            lines.append(lo + 1)
        if lines:
            counts[rel] = lines
    return counts


def read_baseline() -> dict[str, int]:
    if not BASELINE.exists():
        return {}
    data = {}
    for line in BASELINE.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        count, rel = line.split(None, 1)
        data[rel.strip()] = int(count)
    return data


def write_baseline(counts: dict[str, list[int]]) -> None:
    BASELINE.parent.mkdir(parents=True, exist_ok=True)
    body = ["# JCC11003 null-forgiving 测试代码存量基线 — 只许减少，不许增加（ADR 0209）",
            "# 格式: <出现次数> <相对路径>",
            "# 生产代码条目必须为 0；本文件只登记测试代码。"]
    for rel in sorted(counts):
        body.append("%d %s" % (len(counts[rel]), rel))
    BASELINE.write_text("\n".join(body) + "\n", encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--write-baseline", action="store_true")
    args = parser.parse_args()

    counts = collect()
    if args.write_baseline:
        old_baseline = read_baseline()
        increases = [(r, old_baseline[r], len(v)) for r, v in counts.items()
                     if r not in old_baseline or len(v) > old_baseline[r]]
        if increases:
            print("拒绝写入：以下条目相对基线增加（违反只减不增，须先修代码）")
            for rel, old, new in sorted(increases):
                print("  - %s %d -> %d" % (rel, old, new))
            return 1
        write_baseline(counts)
        prod = [r for r in counts if not is_test_path(r)]
        print("基线已写入 %s（测试文件 %d 个，生产违例 %d 个）"
              % (BASELINE.relative_to(ROOT), len(counts) - len(prod), len(prod)))
        return 0

    failures = []
    production = {r: v for r, v in counts.items() if not is_test_path(r)}
    for rel, lines in sorted(production.items()):
        preview = ", ".join(str(n) for n in lines[:8])
        failures.append("生产代码出现 null-forgiving: %s 第 %s 行" % (rel, preview))

    baseline = read_baseline()
    for rel, lines in sorted(counts.items()):
        if rel in production:
            continue
        if rel not in baseline:
            failures.append("测试代码新增 null-forgiving（未登记基线）: %s 共 %d 处" % (rel, len(lines)))
        elif len(lines) > baseline[rel]:
            failures.append("测试代码 null-forgiving 增加: %s %d -> %d" % (rel, baseline[rel], len(lines)))
        elif len(lines) < baseline[rel]:
            failures.append("测试代码 null-forgiving 减少但基线未同步: %s %d -> %d（运行 --write-baseline）"
                            % (rel, baseline[rel], len(lines)))

    for rel, count in sorted(baseline.items()):
        if rel not in counts:
            failures.append("基线条目已归零，应删除以免沉淀僵尸豁免: %s（原 %d 处）" % (rel, count))

    if failures:
        print("JCC11003 门禁失败：%d 项" % len(failures))
        for item in failures:
            print("  - " + item)
        return 1

    total = sum(len(v) for v in counts.values())
    print("JCC11003 门禁通过：生产代码 0 处；测试代码存量 %d 处 / %d 个文件（基线一致）"
          % (total, len(counts)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
