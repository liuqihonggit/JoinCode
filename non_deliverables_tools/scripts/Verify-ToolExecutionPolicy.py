#!/usr/bin/env python3
"""执行语义注册表门禁 — 把 node.yaml 的真实工具清单与 tool_execution.yaml 对齐（ADR 0173）。

存在理由：`ToolExecutionPolicy` 永远能解析出一个执行位（未登记即 defaults.execution = sync），
这个"永远有答案"的默认值正好会掩盖漂移：新增一个会跑几分钟的工具、忘了登记，
它在运行时看起来和 `read` 一样"秒级完成"。本门禁把这种静默兜底变成可检查的差异。

检查项（任一失败即退出码 1）：
  1. node.yaml 里出现的每个组都必须在注册表里有显式声明（缺组 → 该组全部工具静默退回 sync）
  2. 注册表里引用的组 / 工具 id 必须真实存在于对应 node.yaml（死登记 = 描述了一个不存在的工具）
  3. execution 取值合法；bounded / backend 必须显式声明 sync_budget_seconds（组级或工具级）
  3b. retry（DSG066）取值只接受 none / transient（defaults / unregistered / 组 / 工具四级）
  4. unregistered 段必须存在且预算合法（MCP / 插件等动态工具的兜底，ADR 0220）
  5. 报告每个组"仅靠组默认解析"的工具数量 —— 不是失败项，但要在评审里看得见

用法: python non_deliverables_tools/scripts/Verify-ToolExecutionPolicy.py [--json]
退出码: 0 全部一致 / 1 有漂移。
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
GROUPS_DIR = REPO / "modules/tools/cli_nodes/groups"
POLICY_FILE = REPO / "resources/tools/tool_execution.yaml"

# node.yaml 是生成物，格式稳定：`- id: xxx` 紧跟 `mode: yyy`（中间可能夹 aliases）。
TOOL_ID_RE = re.compile(r"^\s+-\s+id:\s*(.+?)\s*$")
GROUP_ID_RE = re.compile(r"^id:\s*(.+?)\s*$")
EXECUTION_VALUES = {"control", "sync", "bounded", "backend"}
RETRY_VALUES = {"none", "transient"}


def fail(message: str) -> None:
    """打印失败原因并以退出码 1 结束 — 与仓库其它 Verify-*.py 同口径。"""
    print(f"[FAIL] {message}")
    sys.exit(1)


def strip_quotes(value: str) -> str:
    """去掉 YAML 标量两侧的引号（node.yaml 的 `??` 这类 id 是被引号包住的）。"""
    value = value.strip()
    if len(value) >= 2 and value[0] == value[-1] and value[0] in {'"', "'"}:
        return value[1:-1]
    return value


def load_primary_tools() -> list[str]:
    """一级基础工具（base.yaml）同样登记执行位，归入伪组 primary（DSG068）。"""
    base_file = REPO / "resources/tools/base.yaml"
    if not base_file.exists():
        fail(f"找不到基础工具清单: {base_file}")
    tools: list[str] = []
    in_tools = False
    for line in base_file.read_text(encoding="utf-8").splitlines():
        if re.match(r"^tools:\s*$", line):
            in_tools = True
            continue
        if in_tools and line and not line.startswith(" "):
            in_tools = False
        if not in_tools:
            continue
        match = TOOL_ID_RE.match(line)
        if match:
            tools.append(strip_quotes(match.group(1)))
    return tools


def load_node_tools() -> dict[str, list[str]]:
    """读取 13 个 node.yaml + base.yaml，返回 {组id: [工具id, ...]}。

    只解析 `tools:` 段内的 `- id:`（组自身的 `id:` 在行首，缩进不同，天然排除）。
    """
    groups: dict[str, list[str]] = {}
    if not GROUPS_DIR.exists():
        fail(f"找不到分组目录: {GROUPS_DIR}")

    for node_file in sorted(GROUPS_DIR.glob("*/node.yaml")):
        group_id = node_file.parent.name
        tools: list[str] = []
        in_tools = False
        for line in node_file.read_text(encoding="utf-8").splitlines():
            if re.match(r"^tools:\s*$", line):
                in_tools = True
                continue
            if in_tools and line and not line.startswith(" "):
                in_tools = False
            if not in_tools:
                continue
            match = TOOL_ID_RE.match(line)
            if match:
                tools.append(strip_quotes(match.group(1)))
        groups[group_id] = tools

    if not groups:
        fail(f"{GROUPS_DIR} 下没有任何 node.yaml")
    groups["primary"] = load_primary_tools()
    return groups


class PolicyGroup:
    """注册表里的一个组条目 — 只需要 id / execution / budget / 工具覆盖。"""

    def __init__(self, group_id: str) -> None:
        self.id = group_id
        self.execution: str | None = None
        self.budget: int | None = None
        self.retry: str | None = None
        self.tools: dict[str, dict[str, object]] = {}


def load_policy() -> tuple[dict[str, object], dict[str, object], dict[str, PolicyGroup]]:
    """独立解析注册表 —— 不依赖 .NET 构建，字段少且结构固定，重复实现可接受。

    结构固定为两级缩进：组条目在 indent=2（`- id:`），工具条目在 indent=6（`- id:`）。
    必须按缩进判定：组级与工具级都是 `- id:`，只看行内容会把每个工具当成一个组。
    顶层段（indent=0）有三类：`schema_version` / `defaults` / `unregistered` / `groups` ——
    `unregistered` 的子键同样是 indent=2，不按段区分会把它误并入 defaults（ADR 0220）。
    """
    if not POLICY_FILE.exists():
        fail(f"找不到执行语义注册表: {POLICY_FILE}")

    defaults: dict[str, object] = {}
    unregistered: dict[str, object] = {}
    groups: dict[str, PolicyGroup] = {}
    current_group: PolicyGroup | None = None
    current_tool: dict[str, object] | None = None
    section: str | None = None

    for raw in POLICY_FILE.read_text(encoding="utf-8").splitlines():
        line = raw.split("#", 1)[0].rstrip()
        if not line.strip():
            continue
        indent = len(line) - len(line.lstrip())
        key = line.strip()

        if indent == 0:
            current_group = None
            current_tool = None
            if key.startswith("schema_version:"):
                defaults["schema_version"] = strip_quotes(key.split(":", 1)[1])
                section = None
            elif key.startswith("unregistered:"):
                section = "unregistered"
            elif key.startswith("groups:"):
                section = "groups"
            else:
                section = None
            continue

        # defaults / unregistered 段（indent=2，非列表）
        if indent == 2 and not key.startswith("-"):
            name, _, value = key.partition(":")
            if section == "unregistered":
                unregistered[name.strip()] = strip_quotes(value)
            else:
                defaults[name.strip()] = strip_quotes(value)
            continue

        if indent == 2 and key.startswith("- id:"):
            current_group = PolicyGroup(strip_quotes(key.split(":", 1)[1]))
            groups[current_group.id] = current_group
            current_tool = None
            continue

        if indent == 4 and current_group is not None and not key.startswith("-"):
            name, _, value = key.partition(":")
            name, value = name.strip(), strip_quotes(value)
            if name == "execution":
                current_group.execution = value
            elif name == "sync_budget_seconds":
                current_group.budget = int(value)
            elif name == "retry":
                current_group.retry = value
            continue

        if indent == 6 and current_group is not None and key.startswith("- id:"):
            tool_id = strip_quotes(key.split(":", 1)[1])
            current_tool = {"execution": None, "sync_budget_seconds": None, "retry": None}
            current_group.tools[tool_id] = current_tool
            continue

        if indent == 8 and current_tool is not None and not key.startswith("-"):
            name, _, value = key.partition(":")
            name, value = name.strip(), strip_quotes(value)
            if name == "execution":
                current_tool["execution"] = value
            elif name == "sync_budget_seconds":
                current_tool["sync_budget_seconds"] = int(value)
            elif name == "retry":
                current_tool["retry"] = value

    if "schema_version" not in defaults:
        fail("注册表缺少 schema_version")
    return defaults, unregistered, groups


def validate(
    defaults: dict[str, object],
    unregistered: dict[str, object],
    groups: dict[str, PolicyGroup],
    node_tools: dict[str, list[str]],
) -> list[str]:
    """执行五项检查，返回问题列表（空 = 通过）。"""
    problems: list[str] = []
    if str(defaults.get("schema_version")) != "1":
        problems.append(f"schema_version 必须为 1，实际为 {defaults.get('schema_version')!r}")

    default_execution = str(defaults.get("execution") or "sync")
    if default_execution not in EXECUTION_VALUES:
        problems.append(f"defaults.execution 非法: {default_execution}")
    default_retry = str(defaults.get("retry") or "none").strip()
    if default_retry not in RETRY_VALUES:
        problems.append(f"defaults.retry 非法: {default_retry}")

    # 未登记工具策略（ADR 0220）：缺失时运行时会退回 defaults（sync 无预算 = 无限前台等待），
    # 而 MCP / 插件工具永远进不了 node.yaml，正是最需要兜底的一类 —— 必须显式声明。
    if not unregistered:
        problems.append("缺少 unregistered 段 → MCP / 插件等未登记工具会退回 defaults（sync 无预算）")
    else:
        unregistered_execution = str(unregistered.get("execution") or default_execution)
        if unregistered_execution not in EXECUTION_VALUES:
            problems.append(f"unregistered.execution 非法: {unregistered_execution}")
        elif unregistered_execution in {"bounded", "backend"} and unregistered.get("sync_budget_seconds") is None:
            problems.append(f"unregistered 为 {unregistered_execution} 但未显式声明 sync_budget_seconds")
        unregistered_retry = str(unregistered.get("retry") or default_retry).strip()
        if unregistered_retry not in RETRY_VALUES:
            problems.append(f"unregistered.retry 非法: {unregistered_retry}")

    for group_id, tools in node_tools.items():
        if group_id not in groups:
            problems.append(f"组 '{group_id}'（{len(tools)} 个工具）未在注册表声明 → 全部工具静默退回 sync")

    for group_id, group in groups.items():
        if group_id not in node_tools:
            problems.append(f"注册表声明了不存在的组 '{group_id}'")
            continue
        effective_group_execution = group.execution or default_execution
        if effective_group_execution not in EXECUTION_VALUES:
            problems.append(f"组 '{group_id}' execution 非法: {effective_group_execution}")
            continue
        if effective_group_execution in {"bounded", "backend"} and group.budget is None:
            problems.append(
                f"组 '{group_id}' 为 {effective_group_execution} 但未显式声明 sync_budget_seconds"
            )
        if group.retry is not None and group.retry.strip() not in RETRY_VALUES:
            problems.append(f"组 '{group_id}' retry 非法: {group.retry}")
        for tool_id, override in group.tools.items():
            if tool_id not in node_tools[group_id]:
                problems.append(f"组 '{group_id}' 登记了不存在的工具 '{tool_id}'")
                continue
            tool_execution = override.get("execution") or effective_group_execution
            budget = override.get("sync_budget_seconds")
            if tool_execution not in EXECUTION_VALUES:
                problems.append(f"工具 '{group_id}/{tool_id}' execution 非法: {tool_execution}")
            elif tool_execution in {"bounded", "backend"} and budget is None and group.budget is None:
                problems.append(f"工具 '{group_id}/{tool_id}' 为 {tool_execution} 但未显式声明 sync_budget_seconds")
            tool_retry = override.get("retry")
            if tool_retry is not None and str(tool_retry).strip() not in RETRY_VALUES:
                problems.append(f"工具 '{group_id}/{tool_id}' retry 非法: {tool_retry}")
    return problems


def report(
    defaults: dict[str, object],
    unregistered: dict[str, object],
    groups: dict[str, PolicyGroup],
    node_tools: dict[str, list[str]],
) -> dict[str, object]:
    """计算分布：每组的执行位构成、覆盖条数、仅靠默认解析的工具数。"""
    default_execution = str(defaults.get("execution") or "sync")
    summary: dict[str, object] = {"groups": {}, "totals": {}, "total_tools": 0, "unregistered": {}}
    summary["unregistered"] = {
        "execution": str(unregistered.get("execution") or default_execution),
        "sync_budget_seconds": unregistered.get("sync_budget_seconds"),
    }

    totals = {"control": 0, "sync": 0, "bounded": 0, "backend": 0}
    for group_id, tools in node_tools.items():
        group = groups.get(group_id)
        group_execution = (group.execution if group and group.execution else default_execution)
        counts = {"control": 0, "sync": 0, "bounded": 0, "backend": 0}
        unregistered = 0
        for tool_id in tools:
            override = group.tools.get(tool_id) if group else None
            execution = (override or {}).get("execution") or group_execution
            counts[execution] = counts.get(execution, 0) + 1
            if override is None:
                unregistered += 1
        summary["groups"][group_id] = {
            "tools": len(tools),
            "group_default": group_execution,
            "counts": counts,
            "tool_overrides": len(group.tools) if group else 0,
            "default_only": unregistered,
        }
        summary["total_tools"] += len(tools)
        for key in totals:
            totals[key] += counts.get(key, 0)
    summary["totals"] = totals
    return summary


def main() -> int:
    as_json = "--json" in sys.argv
    node_tools = load_node_tools()
    defaults, unregistered, groups = load_policy()

    problems = validate(defaults, unregistered, groups, node_tools)
    summary = report(defaults, unregistered, groups, node_tools)

    if as_json:
        print(json.dumps({"ok": not problems, "problems": problems, "summary": summary}, ensure_ascii=False, indent=2))
    else:
        print(f"执行语义注册表: {POLICY_FILE.relative_to(REPO)}")
        print(f"分组数: {len(node_tools)}  工具总数: {summary['total_tools']}")
        unregistered_info = summary["unregistered"]
        budget = unregistered_info.get("sync_budget_seconds")
        budget_text = f" {budget}s" if budget is not None else ""
        print(f"未登记工具(MCP/插件/外部): {unregistered_info['execution']}{budget_text}")
        print()
        print(f"{'组':<8}{'工具':>6}{'覆盖':>6}{'默认解析':>8}  control/sync/bounded/backend")
        for group_id, info in summary["groups"].items():
            counts = info["counts"]
            print(
                f"{group_id:<8}{info['tools']:>6}{info['tool_overrides']:>6}{info['default_only']:>8}  "
                f"{counts['control']}/{counts['sync']}/{counts['bounded']}/{counts['backend']}"
            )
        totals = summary["totals"]
        print()
        print(
            f"合计: control={totals['control']} sync={totals['sync']} "
            f"bounded={totals['bounded']} backend={totals['backend']}"
        )

    if problems:
        print()
        for problem in problems:
            print(f"[FAIL] {problem}")
        return 1
    print()
    print("[OK] node.yaml 与执行语义注册表一致")
    return 0


if __name__ == "__main__":
    sys.exit(main())
