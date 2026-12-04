#!/usr/bin/env python3
"""统计绕过服务装配清单的手写 DI 注册 — manual 台账的度量与门禁。

背景（ADR 0178 D5 / TASK167 §2.5 / ADR 0180）：服务装配已统一由 `services/*.yaml` 声明。
`AddCoreServices` / `AddToolServices` / 各插件 `RegisterServices` 里的 `services.Add*` 是**手写装配**，
本波不重写，但必须可见 —— 否则「服务零件已全覆盖」就是假的，且手写注册会慢慢重新长成第二套真相。

本脚本只做静态统计，不做语义判断：
  1. 扫描 `modules/**/*.cs` 里的 `services.Add(Singleton|Scoped|Transient|HostedService|...`
     （跳过生成物 `*.g.cs`、`obj/`、`bin/`、测试项目）
  2. 与 `resources/composition/manual-services.yaml` 的台账总数比对
  3. 扫描数 > 台账数 → FAIL（新增手写注册没登记），并把新增点按文件列出

用法:
  python non_deliverables_tools/scripts/Scan-ManualServiceRegistrations.py            # 校验
  python non_deliverables_tools/scripts/Scan-ManualServiceRegistrations.py --json     # 输出机器可读清单
  python non_deliverables_tools/scripts/Scan-ManualServiceRegistrations.py --write    # 重算台账总数（人工复核后提交）
退出码: 0 全通过 / 1 有未登记的手写注册。
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
LEDGER = REPO / "resources/composition/manual-services.yaml"
PATTERN = re.compile(
    r"services\.Add(?:Singleton|Scoped|Transient|HostedService|KeyedSingleton|KeyedScoped|KeyedTransient)\b"
)
SKIP_PARTS = ("\\obj\\", "/obj/", "\\bin\\", "/bin/", "_tests\\", "_tests/", ".del")


def scan() -> dict[str, int]:
    """返回「文件相对路径 → 手写注册条数」。"""
    hits: dict[str, int] = {}
    for path in (REPO / "modules").rglob("*.cs"):
        text_path = str(path)
        if any(part in text_path for part in SKIP_PARTS):
            continue
        if path.name.endswith(".g.cs"):
            continue
        try:
            text = path.read_text(encoding="utf-8")
        except UnicodeDecodeError:
            continue
        count = 0
        for line in text.split("\n"):
            stripped = line.lstrip()
            if stripped.startswith(("//", "*", "/*")):
                continue
            # 生成器源码里的 Add* 是**输出字符串**（`sb.AppendLine($"services.AddSingleton...")`），
            # 不是宿主手写装配；计入会让「还剩多少处待收口」失真（ADR 0181 D4）。
            if stripped.startswith("sb.AppendLine("):
                continue
            count += len(PATTERN.findall(line))
        if count:
            hits[path.relative_to(REPO).as_posix()] = count
    return hits


def read_ledger_total() -> int:
    """读取台账里的 total（缺文件/缺字段按 0 处理，便于首次生成）。"""
    if not LEDGER.exists():
        return 0
    for line in LEDGER.read_text(encoding="utf-8").splitlines():
        match = re.match(r"^total:\s*(\d+)\s*$", line)
        if match:
            return int(match.group(1))
    return 0


def main() -> int:
    hits = scan()
    total = sum(hits.values())
    as_json = "--json" in sys.argv
    write = "--write" in sys.argv

    if as_json:
        print(json.dumps({"total": total, "files": hits}, ensure_ascii=False, indent=2, sort_keys=True))
        return 0

    if write:
        print(f"扫描到 {total} 处手写 DI 注册（{len(hits)} 个文件）。")
        print("把 total 写入台账：")
        print(f"  total: {total}")
        return 0

    ledger_total = read_ledger_total()
    top = sorted(hits.items(), key=lambda kv: -kv[1])[:8]
    print("═══ 手写 DI 注册（绕过 services/*.yaml 清单）═══")
    for path, count in top:
        print(f"  {count:4d}  {path}")
    if len(hits) > len(top):
        print(f"  … 其余 {len(hits) - len(top)} 个文件")
    print(f"  合计: {total} 处 / 台账登记 {ledger_total} 处")

    if total > ledger_total:
        print()
        print(f"[FAIL] 有 {total - ledger_total} 处手写注册未登记到 {LEDGER.relative_to(REPO).as_posix()}。")
        print("  处置: ① 迁到 services/*.yaml 清单（首选）；② 确属基础设施手动装配，则把 total 抬到实际值并在台账写清原因。")
        return 1

    print("  [OK] 手写注册未超出台账基线（只减不增）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
