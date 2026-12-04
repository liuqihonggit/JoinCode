#!/usr/bin/env python3
"""校验零件目录三方一致 — 「profile 声明 ↔ 零件目录 ↔ 工厂实现」。

背景（ADR 0178 D1 / TASK165 S5）：装配有三份真相（DI 真装配 / 节点工厂 / 域内声明）。
Verify-NodeConsistency.py 只比对「声明 ↔ 工厂」；本门禁把 P0 新增的 parts 段也纳入，
于是「契约对不对」「ID 会不会撞」「目录规模与声明规模是否自洽」也变成机器判据。

检查项：
  1. verification 三个数组全空（复用旧口径，避免两套判定分叉）
  2. parts.nodeCount == nodeCount（节点零件数 = 工厂键数）
  3. parts.byKind 之和 == consumerCount（每个消费点恰好记一次）
  4. 每个消费点的 contract 与 root.yaml 的 consumers 映射一致
  5. parts.factorySources.both == 0（同一节点不得既有手写工厂又有目录来源）
  6. schema == 1
  7. services 明细条数 == serviceCount，且 (id, implementation) 不重复（TASK167 / ADR 0179）
     —— 同一 id 允许多实现共享一个开关（ADR 0179），但同一实现的同一 id 只能有一条
  8. resources/composition/services/*.yaml 里写的 service/IXxx 必须精确命中目录 ID
     —— 否则「禁用一条不存在的零件」会静默成功，看起来什么都没坏；不再做前缀匹配，
        因为多实现不再拉长 ID，前缀放行会让两层 ID 规则重新分叉

用法: python non_deliverables_tools/scripts/Verify-PartCatalog.py [jcc.exe 路径 | --dump <json 路径>]
退出码: 0 全通过 / 1 有漂移。
"""
from __future__ import annotations

import json
import pathlib
import subprocess
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
ROOT_MANIFEST = REPO / "resources/composition/root.yaml"
DEFAULT_JCC = REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"
VALID_CONTRACTS = {"middleware", "guard", "provider", "role", "capability", "command-group"}
SERVICES_DIR = REPO / "resources/composition/services"


def load_report(argv: list[str]) -> dict:
    """取 dump 报告 — 显式给 json 路径（门禁脚本链）或现场跑 exe（真机口径）。"""
    if len(argv) >= 2 and argv[0] == "--dump":
        return json.loads(pathlib.Path(argv[1]).read_text(encoding="utf-8"))

    jcc = pathlib.Path(argv[0]) if argv else DEFAULT_JCC
    if not jcc.exists():
        print(f"[FAIL] 找不到 jcc 可执行文件: {jcc}（先构建 modules/apps/cli/JoinCode.csproj）")
        sys.exit(1)
    proc = subprocess.run(
        [str(jcc), "--dump-nodes", "--json"],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=60,
    )
    if proc.returncode != 0:
        print(f"[FAIL] jcc --dump-nodes --json 退出码 {proc.returncode}\n{proc.stderr[-2000:]}")
        sys.exit(1)
    return json.loads(proc.stdout)


def parse_root_contracts() -> dict[str, str]:
    """读 root.yaml 的 consumers 契约表（与生成器同一份声明源）。"""
    contracts: dict[str, str] = {}
    in_consumers = False
    for line in ROOT_MANIFEST.read_text(encoding="utf-8").split("\n"):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        if line.startswith("consumers:"):
            in_consumers = True
            continue
        if not line.startswith(" "):
            in_consumers = False
            continue
        if not in_consumers:
            continue
        key, _, value = line.strip().partition(":")
        if key and value.strip():
            contracts[key.strip()] = value.strip()
    return contracts


def read_service_part_ids() -> dict[str, tuple[str, bool]]:
    """读 services/*.yaml 里声明的服务零件 ID → (文件名, 是否带编译期已校验的注册声明)。

    带 type: / factory: / instance: 的条目由编译期生成器校验（type: → JCC4030/4031/4032，
    factory/instance → JCC4033/4034/4035）；声明所在程序集可能不在 Composition 的目录闭包里
    （如 Pipelines，ADR 0182 D7），因此允许只出现在清单、不出现在目录（ADR 0180 §2.7）。
    """
    declared: dict[str, tuple[str, bool]] = {}
    if not SERVICES_DIR.exists():
        return declared
    for path in sorted(SERVICES_DIR.glob("*.yaml")):
        current: str | None = None
        current_typed = False
        for line in path.read_text(encoding="utf-8").splitlines():
            stripped = line.strip()
            if stripped.startswith("#"):
                continue
            if stripped.startswith("- id:"):
                if current is not None:
                    declared[current] = (path.name, current_typed)
                value = stripped[len("- id:"):].strip().strip('"')
                current = value or None
                current_typed = False
                continue
            if current is not None and stripped.startswith(("type:", "factory:", "instance:", "envSwitch:")):
                current_typed = True
        if current is not None:
            declared[current] = (path.name, current_typed)
    return declared


def main() -> int:
    report = load_report(sys.argv[1:])
    problems: list[str] = []

    if report.get("schema") != 1:
        problems.append(f"dump schema={report.get('schema')}，期望 1（P0 报告格式）")

    verification = report.get("verification") or {}
    for key, label in (
        ("declaredWithoutFactory", "声明无工厂"),
        ("factoryWithoutDeclaration", "工厂无声明"),
        ("duplicateInExclusiveConsumer", "互斥契约内重复"),
    ):
        items = verification.get(key) or []
        if items:
            problems.append(f"{label}: {len(items)} 项 —— {', '.join(items[:5])}")

    parts = report.get("parts") or {}
    node_count = report.get("nodeCount")
    consumer_count = report.get("consumerCount")

    if parts.get("nodeCount") != node_count:
        problems.append(f"parts.nodeCount={parts.get('nodeCount')} 与 nodeCount={node_count} 不一致（目录与工厂键不同源）")

    by_kind = parts.get("byKind") or {}
    if sum(by_kind.values()) != consumer_count:
        problems.append(f"parts.byKind 之和={sum(by_kind.values())} 与 consumerCount={consumer_count} 不一致")

    root_contracts = parse_root_contracts()
    for consumer_dto in report.get("consumers") or []:
        consumer_id = consumer_dto.get("consumerId")
        contract = consumer_dto.get("contract")
        if contract not in VALID_CONTRACTS:
            problems.append(f"消费点 '{consumer_id}' 的 contract '{contract}' 非法")
            continue
        expected = root_contracts.get(consumer_id)
        if expected is None:
            problems.append(f"消费点 '{consumer_id}' 未在 root.yaml consumers 段登记")
        elif expected != contract:
            problems.append(
                f"消费点 '{consumer_id}' 的 contract 与 root.yaml 不一致：dump='{contract}' root.yaml='{expected}'"
            )

    factory_sources = parts.get("factorySources") or {}
    both = factory_sources.get("both")
    if both:
        problems.append(f"factorySources.both={both}（同一节点同时有手写工厂与目录来源，装配结果取决于优先级）")

    services = parts.get("services")
    if not isinstance(services, list):
        problems.append("dump 里没有 parts.services 明细（jcc 版本过旧，TASK167 引入）")
    else:
        if len(services) != parts.get("serviceCount"):
            problems.append(
                f"parts.services 明细 {len(services)} 条与 serviceCount={parts.get('serviceCount')} 不一致"
            )
        # ADR 0179：同一 id 被多个实现共享是设计（一个开关关掉整个能力），
        # 但同一实现的同一 id 重复出现说明生成器重复产出，必须红。
        pairs = [(s.get("id"), s.get("implementation")) for s in services]
        duplicated = {p for p in pairs if pairs.count(p) > 1}
        if duplicated:
            preview = ", ".join(f"{i}({impl})" for i, impl in sorted(duplicated)[:5])
            problems.append(f"服务零件 (id, implementation) 重复: {preview}")

        known = {s.get("id") for s in services}
        # 精确匹配：多实现不再拉长 ID（ADR 0179），前缀放行会让两套 ID 规则重新分叉。
        for part_id, (file, typed) in read_service_part_ids().items():
            if part_id in known:
                continue
            # 宿主程序集（Engine / CLI）的服务在目录闭包外，ID 由编译期生成器校验（ADR 0180）。
            if typed:
                continue
            problems.append(f"services/{file} 引用了不存在的服务零件 '{part_id}'（dump 里没有这个 ID）")

    if problems:
        for item in problems:
            print(f"[FAIL] {item}")
        print(f"\n[FAIL] 共 {len(problems)} 项问题")
        return 1

    print(
        "[OK] 零件目录一致: "
        f"nodes={parts.get('nodeCount')} services={parts.get('serviceCount')} "
        f"consumers={consumer_count} byKind={by_kind} "
        f"factorySources={factory_sources}"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
