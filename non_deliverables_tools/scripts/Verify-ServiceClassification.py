#!/usr/bin/env python3
"""服务装配清单门禁 — `services/*.yaml` 必须覆盖零件目录里的每个服务，且条目只增不减。

背景（ADR 0180）：服务装配的唯一真相是 `resources/composition/services/*.yaml`，
条目携带 `type:`（实现类型）/ `factory:`（静态工厂零件）/ `instance:`（静态成员）之一与可选 `lifetime:`，
源码生成器据此产出 DI 注册（类上不再有 `[Register]`，ADR 0182）。

两条判据：
1. **覆盖**：`jcc --dump-nodes --json` 里每个服务 id（零件目录 = Composition 最宽闭包）都必须在清单里声明；
   Engine / CLI 这类宿主程序集自注册的服务不在目录里，允许只出现在清单（由编译期生成器校验）。
2. **不丢声明**：带注册声明（`type:` / `factory:` / `instance:`）的条目数不低于基线（只增不减）；
   三者都没有等于没注册，直接判红。

比较 `service-classification-baseline.txt`：
- 条目数低于基线 → `[FAIL]`（只增不减）
- 等于基线 → `[OK]`
- 高于基线 → `[OK]` 并提示用 `--write` 抬基线

用法:
  python non_deliverables_tools/scripts/Verify-ServiceClassification.py
  python non_deliverables_tools/scripts/Verify-ServiceClassification.py --dump <json>
  python non_deliverables_tools/scripts/Verify-ServiceClassification.py --write   # 抬基线到当前值
退出码: 0 通过（含 jcc 不存在时的 SKIP）/ 1 覆盖缺失、缺注册声明或基线缺失。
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


def read_declarations() -> tuple[dict[str, str], int, list[str], int]:
    """读 services/*.yaml 的声明。

    返回 (id → 首个文件名, 已声明注册的条目数, 缺注册声明的条目列表, 服务 id 条目总数)。

    注册声明可以是 type:（实现类型）、factory:（静态工厂零件）或 instance:（静态成员），
    见 ADR 0182；三者都没有等于没注册，直接判红。
    """
    declared: dict[str, str] = {}
    typed = 0
    untyped: list[str] = []
    total_entries = 0
    if not SERVICES_DIR.exists():
        return declared, typed, untyped, total_entries

    for path in sorted(SERVICES_DIR.glob("*.yaml")):
        current: str | None = None
        current_typed = False
        for line in path.read_text(encoding="utf-8").splitlines():
            stripped = line.strip()
            if not stripped or stripped.startswith("#"):
                continue
            if stripped.startswith("- id:"):
                if current is not None and not current_typed:
                    untyped.append(f"{path.name}:{current}")
                value = stripped[len("- id:"):].strip().strip('"')
                current = value if value.startswith(SERVICE_PREFIX) else None
                current_typed = False
                if current is not None:
                    total_entries += 1
                    declared.setdefault(current, path.name)
                continue
            if current is not None and stripped.startswith(("type:", "factory:", "instance:", "envSwitch:")):
                current_typed = True
                typed += 1
        if current is not None and not current_typed:
            untyped.append(f"{path.name}:{current}")
    return declared, typed, untyped, total_entries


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
        "# 服务装配清单基线（ADR 0180）——只增不减，由 Verify-ServiceClassification.py 读写。\n"
        "# 口径：services/*.yaml 里带 type: 的服务条目数 = `jcc --dump-nodes --json` 的 parts.serviceCount。\n"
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

    parts = report.get("parts") or {}
    services = parts.get("services")
    if not isinstance(services, list):
        print("[FAIL] dump 里没有 parts.services 明细（jcc 版本过旧，TASK167 引入）")
        return 1

    known_ids = {item.get("id") for item in services if item.get("id")}
    total = len(services)
    service_count = parts.get("serviceCount", total)
    declared, typed, untyped, total_entries = read_declarations()

    if write:
        write_baseline(typed)
        print(f"[OK] typed={typed} entries={total_entries} serviceCount={service_count} baseline={typed}（已写入基线）")
        return 0

    if untyped:
        print(
            f"[FAIL] {len(untyped)} 个服务条目缺注册声明（type: / factory: / instance:，清单是装配唯一真相）: "
            + ", ".join(untyped[:5])
        )
        return 1

    uncovered = sorted(known_ids - set(declared))
    if uncovered:
        print(
            f"[FAIL] 零件目录里有 {len(uncovered)} 个服务 id 未在清单声明: {', '.join(uncovered[:8])}\n"
            "处置: 每个目录服务都要有一条带 type: 的声明；新增服务要同步补清单。"
        )
        return 1

    host_only = sorted(set(declared) - known_ids)

    baseline = read_baseline()
    if baseline is None:
        print(
            f"[FAIL] 基线文件缺失或无法解析: {BASELINE}\n"
            "处置: 先跑一次 --write 建立基线并提交（只增不减需要一条明确的起点）。"
        )
        return 1

    if typed < baseline:
        print(
            f"[FAIL] 服务装配声明回退: typed={typed} baseline={baseline}"
            f"（少了 {baseline - typed} 条）。\n"
            "处置: 把被删掉的声明补回来 —— services/*.yaml 只增不减。"
        )
        return 1

    suffix = f" hostOnly={len(host_only)}" if host_only else ""
    if typed > baseline:
        print(
            f"[OK] typed={typed} serviceIds={len(known_ids)} baseline={baseline}{suffix}\n"
            f"[OK] 声明数高于基线，请用 --write 把基线抬到 {typed}（否则下次回退不会被发现）"
        )
        return 0

    print(f"[OK] typed={typed} serviceIds={len(known_ids)} baseline={baseline}{suffix}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
