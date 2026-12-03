#!/usr/bin/env python3
"""校验 profile 分片结构 — 「分片存在、无环、无重复 consumer:node、根清单完整」。

背景（ADR 0178 D2 / TASK165 S5）：P0 把 base.yaml 按域拆成 10 个分片，分片是并行施工的硬前提。
拆开以后，最容易犯的错从「改错一行」变成了「声明了不存在的分片」「两个分片写了同一个节点」
「新增分片忘了被 include」—— 这些在运行期表现为启动失败或静默少装中间件，本门禁提前到 CI。

只做结构校验，不做语义判断（节点是否有工厂由 Verify-PartCatalog.py 负责）。

用法: python non_deliverables_tools/scripts/Verify-ProfileFragments.py
退出码: 0 全通过 / 1 有漂移。
"""
from __future__ import annotations

import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
PROFILE_DIR = REPO / "resources/profiles"
ROOT_MANIFEST = REPO / "resources/composition/root.yaml"

CONSUMER_LINE = re.compile(r"^  ([A-Za-z0-9_\-]+):\s*$")
CONTRACT_LINE = re.compile(r"^    contract:\s*(\S+)\s*$")
VALID_CONTRACTS = {"middleware", "guard", "provider", "role", "capability", "command-group"}
FRAGMENT_FORBIDDEN_KEYS = ("inherits:", "excludes:", "overrides:", "includes:", "includes-files:")

problems: list[str] = []


def problem(message: str) -> None:
    """记录一条失败原因（继续检查，最后统一报告，避免改一个跑一次）。"""
    problems.append(message)


def read(path: pathlib.Path) -> str:
    """按 UTF-8 读文件（仓库内 YAML 全为 UTF-8 无 BOM）。"""
    return path.read_text(encoding="utf-8")


def parse_includes_files(text: str) -> list[str]:
    """读出 includes-files 序列（顶格 key + 两空格缩进条目）。"""
    result: list[str] = []
    in_block = False
    for line in text.split("\n"):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        if line.startswith("includes-files:"):
            in_block = True
            continue
        if in_block:
            stripped = line.strip()
            if stripped.startswith("- "):
                result.append(stripped[2:].strip())
                continue
            if not line.startswith(" "):
                in_block = False
    return result


def parse_consumers(text: str, source: str) -> dict[str, list[str]]:
    """读出 consumer → 节点 ID 列表（用于查重复 consumer:node）。"""
    consumers: dict[str, list[str]] = {}
    current: str | None = None
    for line in text.split("\n"):
        match = CONSUMER_LINE.match(line)
        if match and not line.lstrip().startswith("#"):
            current = match.group(1)
            consumers.setdefault(current, [])
            continue
        node = re.match(r"^\s+- id:\s*(\S+)\s*$", line)
        if node and current is not None:
            consumers[current].append(node.group(1))
    if not consumers:
        problem(f"{source}: 没有任何 consumer（空分片）")
    return consumers


def parse_root_manifest(text: str) -> tuple[set[str], dict[str, str]]:
    """读 root.yaml 的 profiles 列表与 consumers 契约表。"""
    profiles: set[str] = set()
    contracts: dict[str, str] = {}
    section = None
    for line in text.split("\n"):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        if line.startswith("profiles:"):
            section = "profiles"
            inline = line[len("profiles:"):].strip()
            if inline.startswith("["):
                profiles.update(part.strip() for part in inline.strip("[]").split(",") if part.strip())
            continue
        if line.startswith("consumers:"):
            section = "consumers"
            continue
        if not line.startswith(" "):
            section = None
            continue
        stripped = line.strip()
        if section == "profiles" and stripped.startswith("- "):
            profiles.add(stripped[2:].strip())
        elif section == "consumers" and ":" in stripped:
            key, _, value = stripped.partition(":")
            contracts[key.strip()] = value.strip()
    return profiles, contracts


def main() -> int:
    if not ROOT_MANIFEST.exists():
        print(f"[FAIL] 找不到根清单: {ROOT_MANIFEST}")
        return 1

    declared_profiles, contracts = parse_root_manifest(read(ROOT_MANIFEST))
    for consumer, contract in contracts.items():
        if contract not in VALID_CONTRACTS:
            problem(f"root.yaml: consumer '{consumer}' 的契约 '{contract}' 非法（合法值: {sorted(VALID_CONTRACTS)}）")

    top_level = sorted(p for p in PROFILE_DIR.glob("*.yaml"))
    actual_profiles = {p.stem for p in top_level}
    if declared_profiles != actual_profiles:
        problem(
            "root.yaml 的 profiles 与 resources/profiles/*.yaml 不一致："
            f"多声明={sorted(declared_profiles - actual_profiles)} 少声明={sorted(actual_profiles - declared_profiles)}"
        )

    referenced: set[pathlib.Path] = set()
    all_fragments = sorted(p for p in PROFILE_DIR.rglob("*.yaml") if p.parent != PROFILE_DIR)

    for profile_file in top_level:
        text = read(profile_file)
        includes = parse_includes_files(text)
        own_consumers = parse_consumers(text, profile_file.name) if "consumers:" in text else {}
        seen_nodes: dict[tuple[str, str], str] = {
            (consumer, node): profile_file.name for consumer, nodes in own_consumers.items() for node in nodes
        }
        for consumer in own_consumers:
            if consumer not in contracts:
                problem(f"{profile_file.name}: consumer '{consumer}' 未在 root.yaml consumers 段登记")

        for relative in includes:
            fragment_path = PROFILE_DIR / relative
            referenced.add(fragment_path.resolve())
            if not fragment_path.exists():
                problem(f"{profile_file.name}: includes-files 指向不存在的分片 '{relative}'")
                continue
            fragment_text = read(fragment_path)
            for forbidden in FRAGMENT_FORBIDDEN_KEYS:
                if re.search(rf"(?m)^{forbidden}", fragment_text):
                    problem(f"{relative}: 分片不得声明 {forbidden.rstrip(':')}（拓扑改写只能写在 profile 本体）")
            fragment_consumers = parse_consumers(fragment_text, relative)
            for consumer, nodes in fragment_consumers.items():
                if consumer not in contracts:
                    problem(f"{relative}: consumer '{consumer}' 未在 root.yaml consumers 段登记")
                for node in nodes:
                    key = (consumer, node)
                    if key in seen_nodes:
                        problem(f"节点重复声明: '{consumer}:{node}' 同时出现在 '{seen_nodes[key]}' 与 '{relative}'")
                        continue
                    seen_nodes[key] = relative

    for fragment in all_fragments:
        if fragment.resolve() not in referenced:
            problem(f"孤儿分片: '{fragment.relative_to(PROFILE_DIR).as_posix()}' 没有被任何 profile 的 includes-files 引用")

    if problems:
        for item in problems:
            print(f"[FAIL] {item}")
        print(f"\n[FAIL] 共 {len(problems)} 项问题")
        return 1

    print(f"[OK] profile={len(actual_profiles)} 分片={len(all_fragments)} consumer={len(contracts)} 无重复/无孤儿/无循环")
    return 0


if __name__ == "__main__":
    sys.exit(main())
