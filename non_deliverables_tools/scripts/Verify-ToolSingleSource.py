#!/usr/bin/env python3
"""工具单一真相源派生一致性门禁 — tool_exposure.yaml 为唯一登记，其余清单必须精确派生（ADR 0267 / TASK393）。

判定：
  1. tool_exposure.tools == base.yaml 9 基础工具 ∪ cli_groups.yaml 13 组 tool_ids
  2. tool_exposure.tools 中 channel=mcp 的集合 == base.yaml 9 基础工具；dynamic_tools 与 tools 不相交
  3. cli_groups.host_tool_ids 并集 == in_process 工具 − 基础工具 − 门控工具
  4. 每组 placements / state_scopes 与组内逐工具取值精确相等（含 tool_exposure.groups 的 15 组）
  5. 13 组策略文件与组 ID 一一对应

用法：
  python non_deliverables_tools/scripts/Verify-ToolSingleSource.py
"""
from __future__ import annotations

import os
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]
TIMEOUT_SECONDS = 30
EXPOSURE = ROOT / "resources/tools/tool_exposure.yaml"
BASE = ROOT / "resources/tools/base.yaml"
CLI_GROUPS = ROOT / "resources/tools/cli_groups.yaml"
POLICIES = ROOT / "resources/tools/policies"


def load(path: Path) -> dict:
    return yaml.safe_load(path.read_text(encoding="utf-8"))


def diff(label: str, actual: set[str], expected: set[str], problems: list[str]) -> None:
    if actual != expected:
        problems.append(
            f"{label}: 多出 {sorted(actual - expected)[:8]} / 缺失 {sorted(expected - actual)[:8]}"
        )


def check() -> int:
    exp = load(EXPOSURE)
    base = load(BASE)
    cli = load(CLI_GROUPS)
    tools = exp["tools"]
    groups = cli["groups"]
    dynamic = set(exp.get("dynamic_tools", {}))
    base_ids = {t["id"] for t in base["tools"]}
    group_ids = {tid for g in groups for tid in g["tool_ids"]}
    problems: list[str] = []

    diff("tools ↔ base + groups", set(tools), base_ids | group_ids, problems)
    diff("channel=mcp ↔ base", {k for k, v in tools.items() if v.get("channel") == "mcp"}, base_ids, problems)
    if dynamic & set(tools):
        problems.append(f"dynamic_tools 与 tools 相交: {sorted(dynamic & set(tools))}")

    in_process = {k for k, v in tools.items() if v.get("placement") == "in_process"}
    gated = {k for k, v in tools.items() if v.get("gate") != ["always"]}
    host_ids = {tid for g in groups for tid in g.get("host_tool_ids", [])}
    diff("host_tool_ids ↔ in_process − base − gated", host_ids, in_process - base_ids - gated, problems)

    exp_groups = exp["groups"]
    cli_group_ids = {g["id"] for g in groups}
    diff("tool_exposure.groups ↔ primary + cli groups + dynamic", set(exp_groups), {"primary", "dynamic"} | cli_group_ids, problems)

    for g in groups:
        gid = g["id"]
        placements = {tools[tid].get("placement") for tid in g["tool_ids"] if tid in tools}
        scopes = {tools[tid].get("state_scope") for tid in g["tool_ids"] if tid in tools}
        diff(f"cli_groups.{gid}.placements", set(g["placements"]), placements, problems)
        diff(f"cli_groups.{gid}.state_scopes", set(g["state_scopes"]), scopes, problems)
        if gid in exp_groups:
            diff(f"tool_exposure.groups.{gid}.placements", set(exp_groups[gid]["placements"]), placements, problems)
            diff(f"tool_exposure.groups.{gid}.state_scopes", set(exp_groups[gid]["state_scopes"]), scopes, problems)
        if not (POLICIES / f"{gid}.yaml").is_file():
            problems.append(f"policies/{gid}.yaml 缺失")

    for gid, member_ids in (("primary", base_ids), ("dynamic", dynamic)):
        if gid in exp_groups:
            placements = {tools[tid].get("placement") for tid in member_ids if tid in tools}
            scopes = {tools[tid].get("state_scope") for tid in member_ids if tid in tools}
            if gid == "dynamic":
                placements = {exp["dynamic_tools"][tid].get("placement") for tid in member_ids}
                scopes = {exp["dynamic_tools"][tid].get("state_scope") for tid in member_ids}
            diff(f"tool_exposure.groups.{gid}.placements", set(exp_groups[gid]["placements"]), placements, problems)
            diff(f"tool_exposure.groups.{gid}.state_scopes", set(exp_groups[gid]["state_scopes"]), scopes, problems)

    if problems:
        print("[FAIL] 工具单一真相源派生一致性未通过")
        for item in problems:
            print(f"  - {item}")
        return 1
    print(f"[OK] 工具单一真相源派生一致：{len(tools)} 工具 + {len(dynamic)} 动态工具 + {len(groups)} 组 / {len(exp_groups)} 组声明 / {len(base_ids)} 基础工具")
    return 0


def main() -> int:
    with ThreadPoolExecutor(max_workers=1) as pool:
        try:
            return pool.submit(check).result(timeout=TIMEOUT_SECONDS)
        except TimeoutError:
            print(f"[FAIL] 工具单一真相源门禁超过 {TIMEOUT_SECONDS}s 上限")
            os._exit(1)


if __name__ == "__main__":
    sys.exit(main())
