#!/usr/bin/env python3
"""服务分类覆盖率门禁 — 「已分类的服务零件数」只增不减。

背景（TASK167 §7.4 / §7.5）：P2d 把 830 个服务零件逐域往
`resources/composition/services/*.yaml` 里登记。分类本身没有功能效果（清单只写 `id`，
不写 `enabled` / `lifetime`，行为与 `[Register]` 声明一致），所以**没有任何运行期信号
能反映「分类推进了多少」**。缺了这道门禁，唯一的度量就是人去数文件行数 ——
一次「整理格式时顺手删掉几条」会让覆盖率悄悄回退，而且回退后一切照常启动。

口径与 `ServicePartPolicy.Unclassified` 一致：已声明 **且** 真实存在。
- 已声明 = `services/*.yaml` 里出现的 `service/...` id；
- 真实存在 = `jcc --dump-nodes --json` 的 `parts.services` 里有这个 id。
  声明了但目录里没有的 id 不计入（那是 `Verify-PartCatalog.py` 负责判红的问题，
  在这里双报只会让「覆盖率下降」和「写错 id」两件事混成同一条红）。

比较 `service-classification-baseline.txt`：
- 低于基线 → `[FAIL]`（只增不减）
- 等于基线 → `[OK]`
- 高于基线 → `[OK]` 并提示用 `--write` 抬基线

用法:
  python non_deliverables_tools/scripts/Verify-ServiceClassification.py
  python non_deliverables_tools/scripts/Verify-ServiceClassification.py --dump <json>
  python non_deliverables_tools/scripts/Verify-ServiceClassification.py --write   # 抬基线到当前值
退出码: 0 通过（含 jcc 不存在时的 SKIP）/ 1 覆盖率回退或基线缺失。
"""
from __future__ import annotations

import json
import pathlib
import subprocess
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
SERVICES_DIR = REPO / "resources/composition/services"
DEFAULT_JCC = REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"
BASELINE = REPO / "non_deliverables_tools/scripts/service-classification-baseline.txt"
SERVICE_PREFIX = "service/"


def load_report(argv: list[str]) -> dict | None:
    """取 dump 报告 — 显式给 json 路径，或现场跑 exe；exe 不存在返回 None（调用方打 SKIP）。"""
    if len(argv) >= 2 and argv[0] == "--dump":
        return json.loads(pathlib.Path(argv[1]).read_text(encoding="utf-8"))

    jcc = pathlib.Path(argv[0]) if argv else DEFAULT_JCC
    if not jcc.exists():
        return None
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


def read_declared_ids() -> dict[str, str]:
    """读 services/*.yaml 里声明的服务零件 ID（id → 首个声明它的文件名）。"""
    declared: dict[str, str] = {}
    if not SERVICES_DIR.exists():
        return declared
    for path in sorted(SERVICES_DIR.glob("*.yaml")):
        for line in path.read_text(encoding="utf-8").splitlines():
            stripped = line.strip()
            if stripped.startswith("#") or not stripped.startswith("- id:"):
                continue
            value = stripped[len("- id:"):].strip().strip('"')
            if value.startswith(SERVICE_PREFIX):
                declared.setdefault(value, path.name)
    return declared


def read_baseline() -> int | None:
    if not BASELINE.exists():
        return None
    for line in BASELINE.read_text(encoding="utf-8").splitlines():
        stripped = line.strip()
        if stripped.startswith("classified="):
            try:
                return int(stripped.split("=", 1)[1].strip())
            except ValueError:
                return None
    return None


def write_baseline(classified: int) -> None:
    BASELINE.write_text(
        "# 服务分类覆盖率基线（TASK167 P2d）——只增不减，由 Verify-ServiceClassification.py 读写。\n"
        "# 口径：services/*.yaml 里声明、且 `jcc --dump-nodes --json` 的 parts.services 里真实存在的 id 数。\n"
        "# 抬基线：python non_deliverables_tools/scripts/Verify-ServiceClassification.py --write\n"
        f"classified={classified}\n",
        encoding="utf-8",
        newline="\n",
    )


def main() -> int:
    argv = [a for a in sys.argv[1:] if a != "--write"]
    write = "--write" in sys.argv[1:]

    report = load_report(argv)
    if report is None:
        jcc = argv[0] if argv else DEFAULT_JCC
        print(f"[SKIP] 找不到 jcc 可执行文件: {jcc}（先构建 modules/apps/cli/JoinCode.csproj）")
        return 0

    services = (report.get("parts") or {}).get("services")
    if not isinstance(services, list):
        print("[FAIL] dump 里没有 parts.services 明细（jcc 版本过旧，TASK167 引入）")
        return 1

    known = {item.get("id") for item in services}
    total = len(services)
    declared = read_declared_ids()
    missing = sorted(part_id for part_id in declared if part_id not in known)
    classified = len(declared) - len(missing)

    if write:
        write_baseline(classified)
        print(f"[OK] classified={classified} total={total} baseline={classified}（已写入基线）")
        return 0

    baseline = read_baseline()
    if baseline is None:
        print(
            f"[FAIL] 基线文件缺失或无法解析: {BASELINE}\n"
            "处置: 先跑一次 --write 建立基线并提交（只增不减需要一条明确的起点）。"
        )
        return 1

    # 声明了但目录里没有的 id 不计入覆盖率（判红归 Verify-PartCatalog），这里只提示，
    # 免得「覆盖率下降」与「写错 id」两件事混成同一条报错。
    if missing:
        print(f"[WARN] {len(missing)} 个声明 id 在 parts.services 里不存在，未计入覆盖率: {', '.join(missing[:5])}")

    if classified < baseline:
        print(
            f"[FAIL] 服务分类覆盖率回退: classified={classified} total={total} baseline={baseline}"
            f"（少了 {baseline - classified} 条）。\n"
            "处置: 把被删掉的登记补回来 —— services/*.yaml 只增不减；"
            "确实要下调基线，必须在 PR 里说明为什么一类服务不再需要分类。"
        )
        return 1

    if classified > baseline:
        print(
            f"[OK] classified={classified} total={total} baseline={baseline}\n"
            f"[OK] 覆盖率高于基线 {baseline}，请用 --write 把基线抬到 {classified}（否则下次回退不会被发现）"
        )
        return 0

    print(f"[OK] classified={classified} total={total} baseline={baseline}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
