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
  6. 不得出现 TreatWarningsAsErrors=false。它比 NoWarn 更彻底：NoWarn 只关掉指名的码，
     而它把整个项目的编译器警告一起放过（包括 CS86xx 可空性），且从来没写理由。
     2026-12-13 归零实验里清出的 8 处中 7 处是僵尸（删掉后 0 错误），
     第 8 处（WebView2 SDK 的 IL2104/IL3000/IL3002）改成 WarningsNotAsErrors 精确降级。
     需要豁免个别码时用 WarningsNotAsErrors 指名，不要整体关门。
"""

from __future__ import annotations

import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SKIP_DIRS = {".git", ".xxx", ".jcc", "obj", "bin", "artifacts", ".vs", "node_modules", ".nuget"}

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
TWAE_OFF_RE = re.compile(r"<TreatWarningsAsErrors>\s*false\s*</TreatWarningsAsErrors>", re.IGNORECASE)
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


def build_path_index() -> set[str]:
    """全仓路径的小写索引（文件与目录都在内）。

    登记表里的路径强制全小写 —— MSBuild 属性函数不支持 OrdinalIgnoreCase，
    大小写不敏感是靠 Directory.Build.targets 里统一 ToLowerInvariant() 实现的。
    于是存在性检查必须按「忽略大小写」做：Windows/macOS 默认不区分大小写，
    直接 os.path.exists(小写路径) 会通过；CI 的 Linux 区分大小写，同一份登记表
    会全部被判成僵尸条目（2026-12-13 实际发生，16 条全红）。
    """
    index: set[str] = set()
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in dirnames:
            index.add(rel(os.path.join(dirpath, name)).lower())
        for name in filenames:
            index.add(rel(os.path.join(dirpath, name)).lower())
    return index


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
        for match in TWAE_OFF_RE.finditer(text):
            line = text[: match.start()].count("\n") + 1
            errors.append(
                f"{relpath}:{line} 出现 TreatWarningsAsErrors=false\n"
                f"    → 它关闭的是整个项目的编译器警告（含可空性），不只是某个码\n"
                f"    → 要豁免个别码请用 <WarningsNotAsErrors>，并说明为什么必须降级"
            )
    return errors


def check_table() -> list[str]:
    table_path = os.path.join(ROOT, TABLE)
    if not os.path.exists(table_path):
        return [f"{TABLE} 不存在 —— 它是项目级豁免的唯一来源，不能缺失"]

    errors: list[str] = []
    text = open(table_path, "r", encoding="utf-8-sig").read()

    blocks = list(BLOCK_RE.finditer(text))
    if not blocks:
        # 表为空是合法状态（理想状态：没有任何项目级豁免）
        return []

    seen_prefixes: dict[str, int] = {}
    path_index = build_path_index()
    for match in blocks:
        prefix, codes_raw = match.group(1), match.group(2)
        line_no = text[: match.start()].count("\n") + 1

        # 3) 路径小写
        if prefix != prefix.lower():
            errors.append(f"{TABLE}:{line_no} 路径必须全小写 → {prefix}")

        # 3) 防僵尸：路径必须存在（前缀可以对应目录或文件）。
        # 按小写索引比对，理由见 build_path_index 的注释。
        if prefix.lower() not in path_index:
            errors.append(
                f"{TABLE}:{line_no} 僵尸条目，路径不存在 → {prefix}\n"
                f"    → 工程被删/改名后这一条就不再守护任何东西"
            )

        # 5) 重复前缀
        if prefix in seen_prefixes:
            errors.append(
                f"{TABLE}:{line_no} 重复登记 → {prefix}（首次出现在第 {seen_prefixes[prefix]} 行）"
            )
        else:
            seen_prefixes[prefix] = line_no

        # 2) 必须有理由注释 —— 检查块内（PropertyGroup 与 NoWarn 之间）。
        # 原实现看的是 PropertyGroup 之前 10 行，于是靠近区块标题的条目能「借用」
        # 上一条的注释蒙过去（2026-12-13 实际发生：native_gui.host 那条无理由却通过）。
        if "<!--" not in match.group(0):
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
    print(f"[OK] 豁免归零门禁通过：项目文件零 NoWarn、零 TreatWarningsAsErrors=false，登记表 {count} 条（均有理由、路径有效、无 restore 码）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
