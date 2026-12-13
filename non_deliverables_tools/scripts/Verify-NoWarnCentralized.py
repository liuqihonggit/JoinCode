#!/usr/bin/env python3
"""豁免归零门禁（ADR 0210）。

校验五件事，任何一条不满足即失败：

  1. 项目文件（csproj / 子 props）不得出现 NoWarn。
     全仓项目级豁免只能来自 build/Suppressions.props。
     L0 全局策略在根 Directory.Build.props，独立构建树 native_tui 例外。
  2. 登记表每条的前 10 行内必须有注释（写明理由）。无理由的豁免不接受。
  3. 登记表路径必须全小写，且必须指向真实存在的文件（防僵尸条目）。
  4. 登记表不得出现 NU 开头的码 —— restore 不导入 Directory.Build.targets，
     写在那里是静默无效的，只能进 Directory.Build.props。
  5. 同一路径前缀不得被两条登记命中（避免重复登记导致规则码分散）。
"""

from __future__ import annotations

import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SKIP_DIRS = {".git", ".xxx", "obj", "bin", "artifacts", ".vs", "node_modules", ".nuget"}

ALLOWED_NOWARN_FILES = {
    "Directory.Build.props",           # L0 全局策略
    "Directory.Build.targets",         # CS1591 字符串手术唯一处
    "native_tui/Directory.Build.props",  # 刻意不继承根，独立可搬离构建
    "build/Suppressions.props",        # 登记表本身（它的 NoWarn 是登记内容）
}

# 层级 props（作用于一整个子树，形如「52 个测试项目共用一处」）是允许的：
# 「一处管一层」不是散落。但 csproj 里出现 NoWarn 一律禁止。
ALLOWED_NOWARN_PROPS = {
    "modules/Directory.Build.props",
    "test/Directory.Build.props",
    "modules/generators/Directory.Build.props",  # Roslyn 发布跟踪在单仓 ProjectReference 下不适用
}

TABLE = "build/Suppressions.props"

NOWARN_RE = re.compile(r"<NoWarn>(.*?)</NoWarn>", re.DOTALL)
CODE_RE = re.compile(r"\b(?:CS|JCC|NU|IL|VSTHRD|RS|IDE|CA|NETSDK|xUnit)\d+[A-Za-z]*\b")

# 登记表的块格式（与 Suppressions.props 的写法绑定）。
# 注意 PropertyGroup 与 NoWarn 之间夹着理由注释，正则必须允许。
BLOCK_RE = re.compile(
    r"<PropertyGroup Condition=\"\$\(\[System\.String\]::Copy\('\$\(JccProjectRel\)'\)\.StartsWith\('([^']+)'\)\)\">"
    r".*?<NoWarn>([^<]*)</NoWarn>.*?</PropertyGroup>",
    re.DOTALL,
)

RESTORE_PREFIXES = ("NU",)


def rel(path: str) -> str:
    return os.path.relpath(path, ROOT).replace("\\", "/")


def iter_files():
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in filenames:
            if name.endswith((".csproj", ".props", ".targets")):
                yield os.path.join(dirpath, name)


def check_scattered() -> list[str]:
    errors = []
    for path in iter_files():
        relpath = rel(path)
        if relpath in ALLOWED_NOWARN_FILES or relpath in ALLOWED_NOWARN_PROPS:
            continue
        text = open(path, "r", encoding="utf-8-sig", errors="replace").read()
        for match in NOWARN_RE.finditer(text):
            value = " ".join(match.group(1).split())
            line = text[: match.start()].count("\n") + 1
            hint = (
                "层级策略请写进该目录的 Directory.Build.props"
                if relpath.endswith(".csproj")
                else "所有项目级豁免必须合并进登记表"
            )
            errors.append(
                f"{relpath}:{line} 出现 NoWarn: {value}\n"
                f"    → 项目级豁免只能写进 {TABLE}；{hint}"
            )
    return errors


def check_table() -> list[str]:
    table_path = os.path.join(ROOT, TABLE)
    if not os.path.exists(table_path):
        return [f"{TABLE} 不存在 —— 它是项目级豁免的唯一来源，不能缺失"]

    errors: list[str] = []
    text = open(table_path, "r", encoding="utf-8-sig").read()
    lines = text.split("\n")

    blocks = list(BLOCK_RE.finditer(text))
    if not blocks:
        # 表为空是合法状态（理想状态：没有任何项目级豁免）
        return []

    seen_prefixes: dict[str, int] = {}
    for match in blocks:
        prefix, codes_raw = match.group(1), match.group(2)
        line_no = text[: match.start()].count("\n") + 1

        # 3) 路径小写
        if prefix != prefix.lower():
            errors.append(f"{TABLE}:{line_no} 路径必须全小写 → {prefix}")

        # 3) 防僵尸：路径必须存在（前缀可以对应目录或文件）
        target = os.path.join(ROOT, prefix.replace("/", os.sep))
        if not os.path.exists(target):
            errors.append(f"{TABLE}:{line_no} 僵尸条目，路径不存在 → {prefix}")

        # 5) 重复前缀
        if prefix in seen_prefixes:
            errors.append(
                f"{TABLE}:{line_no} 重复登记 → {prefix}（首次出现在第 {seen_prefixes[prefix]} 行）"
            )
        else:
            seen_prefixes[prefix] = line_no

        # 2) 必须有理由注释
        start = max(0, line_no - 11)
        window = "\n".join(lines[start:line_no - 1])
        if "<!--" not in window:
            errors.append(f"{TABLE}:{line_no} 缺少理由注释 → {prefix}")

        # 4) 不得登记 restore 阶段码
        for code in CODE_RE.findall(codes_raw):
            if code.startswith(RESTORE_PREFIXES):
                errors.append(
                    f"{TABLE}:{line_no} 不得登记 {code}（restore 阶段码，登记表对其无效）"
                    f"\n    → 应写入 Directory.Build.props"
                )

    return errors


def main() -> int:
    errors = check_scattered() + check_table()
    if errors:
        print(f"[FAIL] 豁免归零门禁：{len(errors)} 处违规\n")
        for err in errors:
            print(f"  {err}\n")
        return 1

    table_path = os.path.join(ROOT, TABLE)
    text = open(table_path, "r", encoding="utf-8-sig").read()
    count = len(BLOCK_RE.findall(text))
    print(f"[OK] 豁免归零门禁通过：项目文件零 NoWarn，登记表 {count} 条（均有理由、路径有效、无 restore 码）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
