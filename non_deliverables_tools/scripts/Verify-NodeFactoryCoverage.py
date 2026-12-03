#!/usr/bin/env python3
"""真机校验「节点声明 ↔ 运行期工厂来源」的分类一致性 — 启动 jcc 读结构化 dump。

背景（TASK100 S8 / §24）：节点工厂有两份来源，二者边界此前没有机器可判的标记：

  · **手写清单**（`DataDrivenPipelineComposition.BuildLocalNodeFactories()`）——
    P1 之前恰好覆盖**实例型**节点（middleware / guard），它们要由运行期解析器造出实例。
  · **catalog**（`[NodeFactory]` 标注 + `resources/composition/nodes/*.yaml` 绑定 → 生成物）——
    P1 之前只覆盖**声明型**节点（provider / role / capability / command-group）。

断裂点 F1：新节点若两处都漏登记，运行期 `ResolveMiddlewares` 过去只记一条 Warning 就
**静默跳过**该中间件 —— 在安全域等于「少一道守卫」。本门禁把这类漂移变成 CI 红。

P1（ADR 0178 D2 / TASK166 S6）之后格局变了：绑定表迁到 YAML，手写清单恒空，
**实例型节点也由 catalog 提供工厂**（`type:` → `GetRequiredService<T>()`，
`factory:` → `INodeFactory`）。于是本门禁的三条判据变成：

  1. 每个被 profile 声明的节点都必须有工厂来源（既无绑定也无 catalog → FAIL）
  2. 手写清单必须为空 —— 任一节点来源为 `handwritten`/`both` 即 FAIL（双写复发）
  3. 声明型节点（provider / role / capability / command-group）必须在 catalog，
     且**不得**来自手写清单 —— 出现即两份真相（FAIL）

用法: python non_deliverables_tools/scripts/Verify-NodeFactoryCoverage.py [jcc.exe 路径]
退出码: 0 全通过 / 1 有漂移。
"""
from __future__ import annotations

import json
import pathlib
import subprocess
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
JCC = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"

# 契约 → 是否实例型（需要运行期解析器造实例）。
# 与 §24.1 的分类保持一致：middleware / guard = 实例型，其余 = 声明型。
INSTANCE_CONTRACTS = {"middleware", "guard"}
DECLARED_CONTRACTS = {"provider", "role", "capability", "command-group"}


def fail(message: str) -> None:
    """打印失败原因并以退出码 1 结束 — 与既有门禁脚本保持同一口径。"""
    print(f"[FAIL] {message}")
    sys.exit(1)


def main() -> int:
    if not JCC.exists():
        fail(f"找不到 jcc 可执行文件: {JCC}（先构建 modules/apps/cli/JoinCode.csproj）")

    proc = subprocess.run(
        [str(JCC), "--dump-nodes", "--json"],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if proc.returncode != 0:
        fail(f"jcc --dump-nodes --json 退出码 {proc.returncode}\n{proc.stderr[-2000:]}")

    try:
        report = json.loads(proc.stdout)
    except json.JSONDecodeError as ex:
        fail(f"dump 输出不是合法 JSON: {ex}\n输出前 500 字: {proc.stdout[:500]}")

    sources = report.get("factorySources")
    if not isinstance(sources, dict) or not sources:
        fail("dump 输出里没有 factorySources —— jcc 版本太旧（该字段由 TASK100 S8 引入）")

    # 收集每个 (consumerId, nodeId) 的契约（跨 profile 去重）。
    contract_of: dict[tuple[str, str], str] = {}
    for consumer in report.get("consumers") or []:
        cid = consumer.get("consumerId", "")
        contract = consumer.get("contract", "")
        for node in consumer.get("nodes") or []:
            contract_of.setdefault((cid, node.get("id", "")), contract)

    problems: list[str] = []
    handwritten: list[str] = []
    stats: dict[str, dict[str, int]] = {}

    for key, contract in sorted(contract_of.items()):
        label = f"{key[0]}:{key[1]}"
        source = sources.get(label)
        if source is None:
            problems.append(f"{label} —— 被 profile 声明，但既无 YAML 绑定也无 catalog 工厂（运行期会静默跳过）")
            continue

        bucket = stats.setdefault(contract, {})
        bucket[source] = bucket.get(source, 0) + 1

        if source in ("handwritten", "both"):
            handwritten.append(f"{label}（{source}）")

        if contract in INSTANCE_CONTRACTS:
            # P1 之后实例型节点与声明型节点同源（YAML 绑定 → catalog），
            # 唯一要守的线是「不许再回手写清单」。
            if source != "catalog":
                problems.append(
                    f"{label} —— 实例型节点（contract={contract}）来自手写清单；"
                    "P1 后手写清单必须恒空，双写复发会让「删 YAML 不删代码」静默少装中间件"
                )
        elif contract in DECLARED_CONTRACTS:
            if source != "catalog":
                problems.append(
                    f"{label} —— 声明型节点（contract={contract}）却登记在显式清单里，"
                    "两份真相：声明型节点应由 catalog 提供元数据，不进 DI 工厂清单"
                )
        else:
            problems.append(f"{label} —— 未知契约 '{contract}'")

    print("═══ 节点工厂来源分类 ═══")
    for contract in sorted(stats):
        detail = ", ".join(f"{k}={v}" for k, v in sorted(stats[contract].items()))
        kind = "实例型" if contract in INSTANCE_CONTRACTS else "声明型"
        print(f"  {contract:14s}（{kind}）: {detail}")
    print(f"  合计: {len(contract_of)} 个节点 / {len(sources)} 个工厂键")

    instance_total = sum(
        sum(bucket.values()) for contract, bucket in stats.items() if contract in INSTANCE_CONTRACTS
    )
    print(
        f"  实例型节点 {instance_total} 个，工厂全部来自 YAML 绑定"
        "（type: → GetRequiredService / factory: → INodeFactory）"
    )

    if handwritten:
        print(f"  手写清单残留 {len(handwritten)} 个: {', '.join(handwritten[:10])}"
              f"{' …' if len(handwritten) > 10 else ''}")

    if problems:
        print()
        for problem in problems:
            print(f"[FAIL] {problem}")
        return 1

    print("  [OK] 每个声明节点都有工厂来源，且手写清单为空（全部来自 YAML 绑定 + catalog）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
