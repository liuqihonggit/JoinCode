#!/usr/bin/env python3
"""组织层参考页生成/校验：参数目录索引、错误词典、门禁索引。

数据源唯一（本脚本只读、不改业务数据）：
  - resources/config/feature_flags/*.yaml + native_tui/resources/tui_params.yml -> docs/reference/params.md
  - resources/errors/catalog.yaml -> docs/reference/errors.md
  - non_deliverables_tools/scripts/Verify-*.py + .github/workflows/*.yml -> docs/reference/gates.md

用法:
  python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py           # 重新生成
  python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py --check   # CI 校验是否过期
"""
from __future__ import annotations

import argparse
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
FLAGS_DIR = REPO / "resources/config/feature_flags"
TUI_PARAMS = REPO / "native_tui/resources/tui_params.yml"
ERRORS = REPO / "resources/errors/catalog.yaml"
GATES_DIR = REPO / "non_deliverables_tools/scripts"
WORKFLOWS_DIR = REPO / ".github/workflows"
OUT_DIR = REPO / "docs/reference"
GEN_WARN = "> ⚠️ 本文件由 `non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 生成，**不要手改**；改数据源后运行 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 重新生成（CI 校验是否过期）。"


def md_cell(value: str) -> str:
    """转义 Markdown 表格单元格内容。"""
    return value.replace("\\", "\\\\").replace("|", "\\|").replace("\n", " ").strip()


def parse_simple_sequence(text: str, sections: tuple[str, ...], fields: tuple[str, ...]) -> dict[str, list[dict[str, str]]]:
    """解析固定缩进结构的 YAML（单层 `- key:` / `- code:` 序列）。"""
    result: dict[str, list[dict[str, str]]] = {s: [] for s in sections}
    current: str | None = None
    item: dict[str, str] | None = None
    for raw in text.splitlines():
        line = raw.rstrip()
        stripped = line.strip()
        if not stripped or stripped.startswith("#") or stripped.startswith("schema_version:"):
            continue
        m = re.match(r"^([a-z_]+):\s*$", line)
        if m and not line.startswith((" ", "\t")):
            if item is not None and current is not None:
                result[current].append(item)
                item = None
            current = m.group(1) if m.group(1) in sections else None
            continue
        if current is None:
            continue
        m = re.match(r"^\s+-\s+(?:key|code):\s*(.+?)\s*$", line)
        if m:
            if item is not None:
                result[current].append(item)
            item = {"key" if "key" in fields else "code": m.group(1).strip().strip('"\'')}
            continue
        if item is not None:
            m = re.match(r"^\s{2,4}([a-z_]+):\s*(.+?)\s*$", line)
            if m and m.group(1) in fields:
                item[m.group(1)] = m.group(2).strip().strip('"\'')
    if item is not None and current is not None:
        result[current].append(item)
    return result


def load_params() -> tuple[list[dict[str, str]], list[dict[str, str]], list[dict[str, str]], list[dict[str, str]]]:
    """读取 flags / thresholds / parameters（合并各域）与 TUI 参数。"""
    flags: list[dict[str, str]] = []
    thresholds: list[dict[str, str]] = []
    parameters: list[dict[str, str]] = []
    fields = ("key", "env", "type", "default", "fail_safe", "group", "description")
    for file in sorted(FLAGS_DIR.glob("*.yaml"), key=lambda p: p.name):
        doc = parse_simple_sequence(file.read_text(encoding="utf-8"), ("flags", "thresholds", "parameters"), fields)
        flags.extend(doc["flags"])
        thresholds.extend(doc["thresholds"])
        parameters.extend(doc["parameters"])
    tui = parse_simple_sequence(
        TUI_PARAMS.read_text(encoding="utf-8"),
        ("params",),
        ("key", "type", "default", "description"),
    )["params"]
    return flags, thresholds, parameters, tui


def render_params() -> str:
    """生成 docs/reference/params.md。"""
    flags, thresholds, parameters, tui = load_params()
    by_group: dict[str, list[dict[str, str]]] = {}
    for item in parameters:
        by_group.setdefault(item.get("group", "未分组"), []).append(item)
    group_files = {}
    for file in sorted(FLAGS_DIR.glob("params-*.yaml")):
        group_files[file.stem.removeprefix("params-")] = file.name

    out: list[str] = [
        "# 可调开关与参数总表",
        "",
        GEN_WARN,
        "",
        "> 唯一来源是 `resources/config/feature_flags/*.yaml` 分域目录（ADR 0213）与 `native_tui/resources/tui_params.yml`。"
        "AI 建议先读本页的域导航与计数，再按需只读对应分域 YAML。",
        "",
        f"总数：开关 **{len(flags)}** / 阈值 **{len(thresholds)}** / 参数 **{len(parameters)}** / "
        f"TUI 参数 **{len(tui)}**；参数分域 **{len(by_group)}** 个，目录下共 "
        f"**{len(list(FLAGS_DIR.glob('*.yaml')))}** 个分域文件。",
        "",
        "## 参数分域导航",
        "",
        "| 域 | 参数数 | 分域文件 |",
        "|---|---:|---|",
    ]
    for group in sorted(by_group):
        file_name = group_files.get(group, f"params-{group}.yaml")
        out.append(f"| `{group}` | {len(by_group[group])} | [resources/config/feature_flags/{file_name}](../../resources/config/feature_flags/{file_name}) |")
    out += ["", "## 安全开关（flags）", "", "| key | 默认 | env | 说明 |", "|---|---|---|---|"]
    for item in flags:
        out.append(f"| `{md_cell(item['key'])}` | {md_cell(item.get('default', ''))} | `{md_cell(item.get('env', ''))}` | {md_cell(item.get('description', ''))} |")
    out += ["", "## 安全阈值（thresholds）", "", "| key | 默认 | env | 说明 |", "|---|---|---|---|"]
    for item in thresholds:
        out.append(f"| `{md_cell(item['key'])}` | {md_cell(item.get('default', ''))} | `{md_cell(item.get('env', ''))}` | {md_cell(item.get('description', ''))} |")
    out += ["", "## 可调参数（parameters）", ""]
    for group in sorted(by_group):
        items = sorted(by_group[group], key=lambda x: x.get("key", ""))
        out += [
            f"### {group}（{len(items)}）",
            "",
            "| key | 默认 | env | 说明 |",
            "|---|---|---|---|",
        ]
        for item in items:
            out.append(f"| `{md_cell(item.get('key', ''))}` | {md_cell(item.get('default', ''))} | `{md_cell(item.get('env', ''))}` | {md_cell(item.get('description', ''))} |")
        out.append("")
    out += ["## TUI 参数（tui_params.yml）", "", "| key | 类型 | 默认 | 说明 |", "|---|---|---|---|"]
    for item in sorted(tui, key=lambda x: x.get("key", "")):
        out.append(f"| `{md_cell(item.get('key', ''))}` | {md_cell(item.get('type', ''))} | {md_cell(item.get('default', ''))} | {md_cell(item.get('description', ''))} |")
    out.append("")
    return "\n".join(out)


def render_errors() -> str:
    """生成 docs/reference/errors.md。"""
    fields = ("code", "name", "title", "cause", "next_step")
    doc = parse_simple_sequence(ERRORS.read_text(encoding="utf-8"), ("error_codes", "tool_error_codes"), fields)
    out: list[str] = [
        "# 运行时错误词典",
        "",
        GEN_WARN,
        "",
        "> 唯一来源是 [resources/errors/catalog.yaml](../../resources/errors/catalog.yaml)。"
        "代码负责抛错与行为（枚举），本表负责「错误码 → 含义 → 常见原因 → 下一步」的可读组织；门禁 `Verify-ErrorCatalog.py` 对账枚举成员。",
        "",
        f"## 标准错误码 ErrorCode（{len(doc['error_codes'])}）",
        "",
        "| 错误码 | 枚举成员 | 标题 | 常见原因 | 下一步 |",
        "|---|---|---|---|---|",
    ]
    for item in doc["error_codes"]:
        out.append(f"| `{md_cell(item.get('code', ''))}` | `{md_cell(item.get('name', ''))}` | {md_cell(item.get('title', ''))} | {md_cell(item.get('cause', ''))} | {md_cell(item.get('next_step', ''))} |")
    out += [
        "",
        f"## 工具错误码 ToolErrorCode（{len(doc['tool_error_codes'])}）",
        "",
        "| 错误码 | 枚举成员 | 标题 | 常见原因 | 下一步 |",
        "|---|---|---|---|---|",
    ]
    for item in doc["tool_error_codes"]:
        out.append(f"| `{md_cell(item.get('code', ''))}` | `{md_cell(item.get('name', ''))}` | {md_cell(item.get('title', ''))} | {md_cell(item.get('cause', ''))} | {md_cell(item.get('next_step', ''))} |")
    out.append("")
    return "\n".join(out)


def gate_summary(path: pathlib.Path) -> str:
    """取脚本模块 docstring 的首个非空行作为一句话目的。"""
    text = path.read_text(encoding="utf-8")
    m = re.search(r'"""(.*?)"""', text, re.S)
    if not m:
        return "（无模块说明）"
    for line in m.group(1).splitlines():
        stripped = line.strip()
        if stripped:
            return stripped
    return "（无模块说明）"


def render_gates() -> str:
    """生成 docs/reference/gates.md（门禁索引）。"""
    # 排序统一用 p.name（大小写敏感的字符串序）：Windows 下 Path 排序大小写不敏感，
    # 会让 NoHandwritten/NoLock/NodeBridge 等行序与 Linux CI 不一致，导致 --check 误报过期。
    workflows: dict[str, list[str]] = {}
    for wf in sorted(WORKFLOWS_DIR.glob("*.yml"), key=lambda p: p.name):
        text = wf.read_text(encoding="utf-8")
        for script in GATES_DIR.glob("Verify-*.py"):
            if script.name in text:
                workflows.setdefault(script.name, []).append(wf.name)
    out: list[str] = [
        "# 门禁脚本索引",
        "",
        GEN_WARN,
        "",
        "> 数据源：`non_deliverables_tools/scripts/Verify-*.py` 模块说明 + `.github/workflows/*.yml` 引用。"
        "改动相关区域后按本表选跑门禁（本地运行：`python non_deliverables_tools/scripts/<脚本>`）。",
        "",
        f"共 **{len(list(GATES_DIR.glob('Verify-*.py')))}** 个门禁脚本。",
        "",
        "| 门禁脚本 | 目的（取自脚本头说明） | CI 工作流 |",
        "|---|---|---|",
    ]
    for script in sorted(GATES_DIR.glob("Verify-*.py"), key=lambda p: p.name):
        summary = md_cell(gate_summary(script))
        wired = workflows.get(script.name, [])
        ci = "、".join(f"`{name}`" for name in wired) if wired else "—（本地）"
        out.append(f"| [`{script.name}`](../../non_deliverables_tools/scripts/{script.name}) | {summary} | {ci} |")
    out.append("")
    return "\n".join(out)


TARGETS = {
    "params.md": render_params,
    "errors.md": render_errors,
    "gates.md": render_gates,
}


def main() -> None:
    """生成或校验全部组织层参考页。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="只校验生成物是否过期")
    args = parser.parse_args()

    stale: list[str] = []
    for name, render in TARGETS.items():
        target = OUT_DIR / name
        expected = render()
        if args.check:
            current = target.read_text(encoding="utf-8") if target.exists() else None
            if current != expected:
                stale.append(f"docs/reference/{name}")
        else:
            OUT_DIR.mkdir(parents=True, exist_ok=True)
            target.write_text(expected, encoding="utf-8", newline="\n")
            print(f"[OK] 已生成 docs/reference/{name}")
    if args.check:
        if stale:
            print(f"[FAIL] 组织层参考页已过期（运行 Sync-OrgReferenceDocs.py 重新生成）: {stale}")
            sys.exit(1)
        print("[OK] 组织层参考页最新：params.md / errors.md / gates.md")


if __name__ == "__main__":
    main()
