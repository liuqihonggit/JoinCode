#!/usr/bin/env python3
"""校验数据驱动工具执行管道中间件接线完整 — 「service 登记 ↔ nodes 绑定 ↔ profile 装配」。

背景（ADR 0260 / FIX021）：IToolExecutionMiddleware 的 service 零件即使登记在
resources/composition/services/*.yaml 并注册进 DI，只要 nodes/web.yaml 或
profiles/base/web.yaml 漏登记，运行期就会静默少装中间件、不报任何错误。
本门禁把三份手工真相绑成机器判据，缺任一处、重复 id/type/priority 均拦截。

检查项：
  1. services/*.yaml 中 service/IToolExecutionMiddleware 的 type 均被 nodes/web.yaml 的
     tool-execution-pipeline:* 节点声明，且一个类型只对应一个节点
  2. nodes/web.yaml 中每个 tool-execution-pipeline:* 节点都有 type 或 factory，
     且声明的 type 已登记为 service/IToolExecutionMiddleware
  3. nodes/web.yaml 的 tool-execution-pipeline:* 节点 id 与 profiles/base/web.yaml 的
     tool-execution-pipeline.nodes 一一对应（无漏、无多、无重复）
  4. profile 中每个节点都有整数 priority，且同一管道内 priority 不重复

用法: python non_deliverables_tools/scripts/Verify-ToolExecutionMiddlewareWiring.py
退出码: 0 通过 / 1 存在漏接线或漂移。
"""
from __future__ import annotations

import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
SERVICES_DIR = REPO / "resources/composition/services"
NODES_FILE = REPO / "resources/composition/nodes/web.yaml"
PROFILE_FILE = REPO / "resources/profiles/base/web.yaml"
SERVICE_ID = "service/IToolExecutionMiddleware"
PIPELINE = "tool-execution-pipeline"

RE_SERVICE_ID = re.compile(r"^\s*-\s+id:\s*(\S+)\s*$")
RE_TYPE = re.compile(r"^\s+type:\s*(\S+)\s*$")
RE_NODE_KEY = re.compile(rf"^\s*-\s+key:\s*{re.escape(PIPELINE)}:(\S+)\s*$")
RE_NODE_TYPE = re.compile(r"^\s+type:\s*(\S+)\s*$")
RE_NODE_FACTORY = re.compile(r"^\s+factory:\s*(\S+)\s*$")
RE_PROFILE_HEADER = re.compile(rf"^  {re.escape(PIPELINE)}:\s*$")
RE_PROFILE_ID = re.compile(r"^\s*-\s+id:\s*(\S+)\s*$")
RE_PROFILE_PRIORITY = re.compile(r"^\s+priority:\s*(-?\d+)\s*$")


def simple_type_name(raw: str) -> str:
    return raw.strip().split(".")[-1]


def parse_services() -> tuple[dict[str, list[str]], list[str]]:
    """返回 type -> [相对路径:行号]，以及结构错误列表。"""
    types: dict[str, list[str]] = {}
    errors: list[str] = []
    if not SERVICES_DIR.is_dir():
        return types, [f"找不到服务目录: {SERVICES_DIR}"]
    for path in sorted(SERVICES_DIR.glob("*.yaml")):
        lines = path.read_text(encoding="utf-8").splitlines()
        rel = path.relative_to(REPO).as_posix()
        for idx, line in enumerate(lines):
            match = RE_SERVICE_ID.match(line)
            if not match or match.group(1) != SERVICE_ID:
                continue
            type_name = None
            for follow in lines[idx + 1:]:
                if RE_SERVICE_ID.match(follow):
                    break
                type_match = RE_TYPE.match(follow)
                if type_match:
                    type_name = simple_type_name(type_match.group(1))
                    break
            if type_name is None:
                errors.append(f"{rel}:{idx + 1}: {SERVICE_ID} 条目缺少 type")
                continue
            types.setdefault(type_name, []).append(f"{rel}:{idx + 1}")
    return types, errors


def parse_nodes() -> tuple[dict[str, dict[str, str | None]], list[str]]:
    """返回 node_id -> {kind, value, loc}，以及结构错误列表。"""
    nodes: dict[str, dict[str, str | None]] = {}
    errors: list[str] = []
    lines = NODES_FILE.read_text(encoding="utf-8").splitlines()
    rel = NODES_FILE.relative_to(REPO).as_posix()
    for idx, line in enumerate(lines):
        match = RE_NODE_KEY.match(line)
        if not match:
            continue
        node_id = match.group(1)
        if node_id in nodes:
            errors.append(f"{rel}:{idx + 1}: 重复节点 key {PIPELINE}:{node_id}")
            continue
        node_type = None
        node_factory = None
        for follow in lines[idx + 1:]:
            if RE_NODE_KEY.match(follow):
                break
            type_match = RE_NODE_TYPE.match(follow)
            if type_match and node_type is None:
                node_type = simple_type_name(type_match.group(1))
            factory_match = RE_NODE_FACTORY.match(follow)
            if factory_match and node_factory is None:
                node_factory = factory_match.group(1)
        if (node_type is None) == (node_factory is None):
            errors.append(f"{rel}:{idx + 1}: 节点 {PIPELINE}:{node_id} 必须且只能有 type 或 factory 之一")
            continue
        nodes[node_id] = {
            "kind": "type" if node_type is not None else "factory",
            "value": node_type if node_type is not None else node_factory,
            "loc": f"{rel}:{idx + 1}",
        }
    return nodes, errors


def parse_profile() -> tuple[list[str], dict[str, int | None], list[str]]:
    """返回按 profile 顺序的 node id 列表、priority 映射与结构错误列表。"""
    lines = PROFILE_FILE.read_text(encoding="utf-8").splitlines()
    rel = PROFILE_FILE.relative_to(REPO).as_posix()
    errors: list[str] = []
    header_idx = next((i for i, line in enumerate(lines) if RE_PROFILE_HEADER.match(line)), None)
    if header_idx is None:
        return [], {}, [f"{rel}: 找不到 {PIPELINE}: 配置块"]
    ids: list[str] = []
    priorities: dict[str, int | None] = {}
    current: str | None = None
    for offset, line in enumerate(lines[header_idx + 1:], start=header_idx + 2):
        if line.strip() and not line.lstrip().startswith("#") and len(line) - len(line.lstrip()) <= 2:
            break
        id_match = RE_PROFILE_ID.match(line)
        if id_match:
            current = id_match.group(1)
            if current in priorities:
                errors.append(f"{rel}:{offset}: 重复节点 id {current}")
                continue
            ids.append(current)
            priorities[current] = None
            continue
        priority_match = RE_PROFILE_PRIORITY.match(line)
        if priority_match:
            if current is None:
                errors.append(f"{rel}:{offset}: priority 出现在节点 id 之前")
                continue
            if priorities[current] is not None:
                errors.append(f"{rel}:{offset}: 节点 {current} 重复声明 priority")
                continue
            priorities[current] = int(priority_match.group(1))
    for node_id, priority in priorities.items():
        if priority is None:
            errors.append(f"{rel}: 节点 {node_id} 缺少 priority")
    seen_priority: dict[int, str] = {}
    for node_id, priority in priorities.items():
        if priority is None:
            continue
        if priority in seen_priority:
            errors.append(f"{rel}: priority {priority} 重复（{seen_priority[priority]} 与 {node_id}）")
        else:
            seen_priority[priority] = node_id
    return ids, priorities, errors


def main() -> int:
    service_types, service_errors = parse_services()
    nodes, node_errors = parse_nodes()
    profile_ids, _priorities, profile_errors = parse_profile()
    errors = [*service_errors, *node_errors, *profile_errors]

    if not service_types:
        errors.append(f"未发现任何 {SERVICE_ID} 服务登记")

    typed_nodes: dict[str, str] = {}
    for node_id, entry in nodes.items():
        if entry["kind"] == "type":
            type_name = str(entry["value"])
            if type_name in typed_nodes:
                errors.append(f"类型 {type_name} 重复绑定到节点 {typed_nodes[type_name]} 与 {node_id}")
            else:
                typed_nodes[type_name] = node_id

    for type_name, locs in service_types.items():
        if type_name not in typed_nodes:
            errors.append(f"服务已登记但未接线（缺 nodes/web.yaml 节点）: {type_name} @ {', '.join(locs)}")
    for type_name, node_id in typed_nodes.items():
        if type_name not in service_types:
            errors.append(f"节点 {PIPELINE}:{node_id} 的 type {type_name} 未登记为 {SERVICE_ID}")

    profile_set = set(profile_ids)
    for node_id in nodes:
        if node_id not in profile_set:
            errors.append(f"节点 {PIPELINE}:{node_id} 未在 profiles/base/web.yaml 的 {PIPELINE}.nodes 装配")
    for node_id in profile_ids:
        if node_id not in nodes:
            errors.append(f"profiles/base/web.yaml 节点 {node_id} 在 nodes/web.yaml 无对应 {PIPELINE} 节点")

    if errors:
        for message in errors:
            print(f"[FAIL] {message}")
        print(f"工具执行中间件接线门禁失败：{len(errors)} 处问题")
        return 1

    factory_count = sum(1 for entry in nodes.values() if entry["kind"] == "factory")
    print(
        f"[OK] 工具执行中间件接线一致：{len(service_types)} 个中间件服务 ↔ "
        f"{len(typed_nodes)} 个类型节点 + {factory_count} 个工厂节点 ↔ {len(profile_ids)} 个 profile 节点"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())