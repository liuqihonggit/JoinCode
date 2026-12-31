#!/usr/bin/env python3
"""TASK402 门禁：旧字符串 ID 分层目录、统一 JSON 边界适配与共享实现内核。

校验五件事：
1. 分层目录对账 — resources/jcca/legacy_id_catalog.yaml 与 ids/*.cs 一一对应，无缺登/重登/幽灵条目。
2. 分层合法 — 仅允许 entity_boundary / external_protocol / local_key 三层。
3. 边界适配统一 — 每个 *IdJsonConverter 必须继承 StringIdJsonConverter<Id>，禁止再复制 Read/Write 样板。
4. 旧 ID 不嵌入 ObjectId — 旧强类型 ID 保留外部/局部值语义，不得直接保存 ObjectId（ADR 0241 第四十四条第四款）。
5. 语义实现唯一 — 80 个旧 ID 必须委托 support/StringIdValue 与 support/StringIdCore，禁止在 ID 文件内复制空值归一化、参数校验、序数比较或 GUID 生成逻辑。

用法：
    python non_deliverables_tools/scripts/Verify-LegacyIdCatalog.py
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]
IDS_DIR = ROOT / "modules/abstractions/abstractions_primitives_shared/ids"
SUPPORT_DIR = IDS_DIR / "support"
CATALOG_PATH = ROOT / "resources/jcca/legacy_id_catalog.yaml"
ALLOWED_LAYERS = {"entity_boundary", "external_protocol", "local_key"}
REQUIRED_CORE_FILES = ("StringIdValue.cs", "StringIdCore.cs")
BANNED_RAW_SEMANTICS = {
    "ArgumentNullException": "参数 null 校验",
    "ArgumentException": "参数格式校验",
    "IsNullOrEmpty": "空串归一化",
    "IsNullOrWhiteSpace": "空白归一化",
    "CompareOrdinal": "序数比较",
    "Guid.NewGuid": "标识生成",
    "?? string.Empty": "空值格式化",
}


def main() -> int:
    problems: list[str] = []
    if not CATALOG_PATH.exists():
        print(f"[FAIL] 旧 ID 分层目录不存在: {CATALOG_PATH}")
        return 1
    for core_file in REQUIRED_CORE_FILES:
        if not (SUPPORT_DIR / core_file).is_file():
            problems.append(f"ids/support/{core_file}: 旧 ID 共享内核文件缺失")

    data = yaml.safe_load(CATALOG_PATH.read_text(encoding="utf-8")) or {}
    if data.get("schema_version") != 1:
        problems.append("legacy_id_catalog.yaml: schema_version 必须为 1")
    entries = data.get("ids") or []
    if not isinstance(entries, list):
        print("[FAIL] legacy_id_catalog.yaml: ids 必须是列表")
        return 1

    catalog: dict[str, dict] = {}
    for item in entries:
        if not isinstance(item, dict) or not item.get("name") or not item.get("layer"):
            problems.append(f"legacy_id_catalog.yaml: 条目缺少 name/layer: {item!r}")
            continue
        name = str(item["name"])
        layer = str(item["layer"])
        if layer not in ALLOWED_LAYERS:
            problems.append(f"{name}: 非法分层 {layer!r}")
        if name in catalog:
            problems.append(f"{name}: 目录重复登记")
        catalog[name] = item

    files = sorted(p for p in IDS_DIR.glob("*.cs") if p.is_file())
    file_names = {p.stem for p in files}
    for missing in sorted(set(catalog) - file_names):
        problems.append(f"{missing}: 目录存在但缺少 ids/{missing}.cs")
    for extra in sorted(file_names - set(catalog)):
        problems.append(f"{extra}: ids/{extra}.cs 未在分层目录登记")

    layer_counts = {layer: 0 for layer in ALLOWED_LAYERS}
    for path in files:
        name = path.stem
        entry = catalog.get(name)
        if entry is None:
            continue
        layer_counts[entry["layer"]] += 1
        code = path.read_text(encoding="utf-8")
        if not (
            re.search(rf"\bpublic readonly record struct {re.escape(name)}\b", code)
            or re.search(rf"\bpublic sealed record class {re.escape(name)}\b", code)
        ):
            problems.append(f"ids/{path.name}: 未找到类型的 struct/class 声明")
        if re.search(r"\bObjectId\b", code):
            problems.append(f"ids/{path.name}: 旧字符串 ID 不得直接保存 ObjectId")

        for pattern, label in BANNED_RAW_SEMANTICS.items():
            if pattern in code:
                problems.append(
                    f"ids/{path.name}: 禁止复制{label}实现（发现 {pattern!r}），必须委托 ids/support 共享内核"
                )

        if re.search(rf"\bpublic readonly record struct {re.escape(name)}\b", code):
            if "private readonly StringIdValue _value;" not in code:
                problems.append(f"ids/{path.name}: 结构体 ID 必须使用共享 StringIdValue 存储")
        elif re.search(rf"\bpublic sealed record class {re.escape(name)}\b", code):
            if "StringIdCore." not in code:
                problems.append(f"ids/{path.name}: 引用类型 ID 必须委托 StringIdCore")
        if "StringIdCore." not in code:
            problems.append(f"ids/{path.name}: 必须通过 StringIdCore 复用解析/校验/生成语义")

        converter = f"{name}JsonConverter"
        if f"public sealed class {converter} : StringIdJsonConverter<{name}>" not in code:
            problems.append(f"ids/{path.name}: 转换器必须继承 StringIdJsonConverter<{name}>")
            continue
        converter_slice = code.split(f"public sealed class {converter}", 1)[1]
        if re.search(r"\bpublic override\b", converter_slice):
            problems.append(f"ids/{path.name}: 转换器不得再复制 public override Read/Write 样板")
        if re.search(rf"(?<!StringId)JsonConverter<{re.escape(name)}>", code):
            problems.append(f"ids/{path.name}: 仍存在直连 JsonConverter<{name}> 的旧转换器")

    if problems:
        print(f"[FAIL] 旧 ID 分层门禁: {len(problems)} 项")
        for item in problems:
            print(f"  - {item}")
        return 1

    print(
        "[OK] 旧 ID 分层门禁通过: "
        f"{len(catalog)} 个旧 ID（entity_boundary={layer_counts['entity_boundary']} / "
        f"external_protocol={layer_counts['external_protocol']} / local_key={layer_counts['local_key']}），"
        "全部使用统一 JSON 边界适配器与 StringIdValue/StringIdCore 共享内核"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
