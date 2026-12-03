#!/usr/bin/env python3
"""校验停放台账纪律 — 「未声明零件必须 parked；parked 必须交代原因、ADR、负责人、到期条件」。

背景（ADR 0178 D3 / TASK165 S5）：零件目录建立后，「登记了但故意不装配」会变成一种常态选择。
如果不强制交代原因，这种选择就和「忘了写声明」无法区分 —— 二者在运行期的表现完全一样（少一块功能）。
故：停放必须带 reason/adr/owner/expires，且数量只减不增。

检查项：
  1. parked.yaml 有 schema；条目字段齐全（id/reason/adr/owner/expires）
  2. 同一 id 不重复
  3. 条目数 <= PARKED_BASELINE（抬高基线必须在 PR 里说明并附 ADR）
  4. 给了 --dump 时，parked 的 id 必须在 dump 里真实存在（防「停放一个不存在的零件」）

用法: python non_deliverables_tools/scripts/Verify-ParkedParts.py [--dump <json 路径>]
退出码: 0 全通过 / 1 有漂移。
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
PARKED_MANIFEST = REPO / "resources/composition/parked.yaml"

# 基线：P0 建立时没有任何「登记了但不装配」的零件。
# 抬高基线必须在 PR 说明里给出理由 + ADR 编号，并同步改这个常量（刻意摩擦，不是随手可改的数字）。
PARKED_BASELINE = 0

REQUIRED_FIELDS = ("id", "reason", "adr", "owner", "expires")


def parse_parked() -> list[dict[str, str]]:
    """读 parked 列表 — 条目形如 `  - id: xxx` 后跟两空格缩进的字段。"""
    text = PARKED_MANIFEST.read_text(encoding="utf-8")
    if not re.search(r"(?m)^schema:\s*1\s*$", text):
        raise SystemExit(f"[FAIL] {PARKED_MANIFEST.name} 缺少 schema: 1")

    entries: list[dict[str, str]] = []
    current: dict[str, str] | None = None
    for line in text.split("\n"):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        item = re.match(r"^\s*-\s+([A-Za-z0-9_\-]+):\s*(.*)$", line)
        if item and not line.startswith("    "):
            current = {item.group(1): item.group(2).strip().strip('"')}
            entries.append(current)
            continue
        field = re.match(r"^\s{4,}([A-Za-z0-9_\-]+):\s*(.*)$", line)
        if field and current is not None:
            current[field.group(1)] = field.group(2).strip().strip('"')
    return entries


def main() -> int:
    dump_path = None
    argv = sys.argv[1:]
    if len(argv) >= 2 and argv[0] == "--dump":
        dump_path = pathlib.Path(argv[1])

    entries = parse_parked()
    problems: list[str] = []
    seen: set[str] = set()

    for entry in entries:
        part_id = entry.get("id") or "(缺失)"
        for field in REQUIRED_FIELDS:
            if not entry.get(field):
                problems.append(f"停放零件 '{part_id}' 缺少 {field}")
        if part_id in seen:
            problems.append(f"停放零件 '{part_id}' 重复登记")
        seen.add(part_id)

    if len(entries) > PARKED_BASELINE:
        problems.append(
            f"停放数量 {len(entries)} 超过基线 {PARKED_BASELINE}：新增停放必须带 ADR，并同步抬高脚本基线"
        )

    if dump_path is not None:
        report = json.loads(dump_path.read_text(encoding="utf-8"))
        known = {
            f"{consumer['consumerId']}:{node['id']}"
            for consumer in report.get("consumers") or []
            for node in consumer.get("nodes") or []
        }
        known.update(part.get("id") for part in report.get("parts", {}).get("parked") or [] if part.get("id"))
        for part_id in seen:
            if part_id not in known:
                problems.append(f"停放零件 '{part_id}' 在 dump 里不存在（拼错 id 会让台账变成摆设）")

    if problems:
        for item in problems:
            print(f"[FAIL] {item}")
        print(f"\n[FAIL] 共 {len(problems)} 项问题")
        return 1

    print(f"[OK] 停放台账合规: entries={len(entries)} baseline={PARKED_BASELINE}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
