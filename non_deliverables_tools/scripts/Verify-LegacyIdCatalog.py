#!/usr/bin/env python3
"""TASK402 门禁：旧字符串 ID 分层目录、源生成清单与统一共享内核。

校验五件事：
1. 分层目录对账 — resources/jcca/legacy_id_catalog.yaml 与 ids/LegacyIdManifest.cs 的生成清单一一对应，无缺登/重登/幽灵条目。
2. 分层合法 — 仅允许 entity_boundary / external_protocol / local_key 三层。
3. 单一清单生成 — ids 顶层只保留 LegacyIdManifest.cs，禁止再新增逐 ID 壳文件；每条清单使用合法的 StringIdVariant。
4. 生成器与边界适配统一 — StringId.Generator 已接入共享库 Analyzer，生成模板统一继承 StringIdJsonConverter<Id>，禁止再复制 Read/Write 样板。
5. 语义实现唯一 — 生成模板必须委托 support/StringIdValue 与 support/StringIdCore；清单不得嵌入 ObjectId（ADR 0241 第四十四条第四款）。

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
MANIFEST_PATH = IDS_DIR / "LegacyIdManifest.cs"
CATALOG_PATH = ROOT / "resources/jcca/legacy_id_catalog.yaml"
GENERATOR_DIR = ROOT / "modules/generators/string_id_generator"
GENERATOR_SOURCE = GENERATOR_DIR / "StringIdGenerator.cs"
GENERATOR_PROJECT = GENERATOR_DIR / "StringId.Generator.csproj"
SHARED_PROJECT = ROOT / "modules/abstractions/abstractions_primitives_shared/Abstractions.Primitives.Shared.csproj"
ALLOWED_LAYERS = {"entity_boundary", "external_protocol", "local_key"}
REQUIRED_SUPPORT_FILES = (
    "StringIdValue.cs",
    "StringIdCore.cs",
    "StringIdJsonConverter.cs",
    "StringIdDefinitionAttribute.cs",
)
ALLOWED_VARIANTS = {
    "StructComparable",
    "StructPlain",
    "StructRejectEmpty",
    "StructWhitespace",
    "StructComparableWhitespacePrivateCtor",
    "ClassNormalizeNewGuid",
    "ClassNormalizeNewGuid16",
    "ClassNormalizeNewQuery",
    "ClassNormalizeNewGuidStrictParse",
    "ClassToolId",
    "ClassStrictJson",
}
MANIFEST_ENTRY = re.compile(
    r'\[assembly:\s*JoinCode\.Abstractions\.Ids\.StringIdDefinition\(\s*'
    r'"(?P<name>[A-Za-z_][A-Za-z0-9_]*)"\s*,\s*'
    r'JoinCode\.Abstractions\.Ids\.StringIdVariant\.(?P<variant>[A-Za-z0-9_]+)\s*,',
    re.S,
)
BANNED_RAW_SEMANTICS = {
    "ArgumentNullException": "参数 null 校验",
    "ArgumentException": "参数格式校验",
    "IsNullOrEmpty": "空串归一化",
    "IsNullOrWhiteSpace": "空白归一化",
    "CompareOrdinal": "序数比较",
    "Guid.NewGuid": "标识生成",
    "?? string.Empty": "空值格式化",
}


def check_catalog(problems: list[str]) -> tuple[dict[str, dict], list[dict]]:
    if not CATALOG_PATH.exists():
        problems.append("legacy_id_catalog.yaml: 分层目录不存在")
        return {}, []
    data = yaml.safe_load(CATALOG_PATH.read_text(encoding="utf-8")) or {}
    if data.get("schema_version") != 1:
        problems.append("legacy_id_catalog.yaml: schema_version 必须为 1")
    entries = data.get("ids") or []
    if not isinstance(entries, list):
        problems.append("legacy_id_catalog.yaml: ids 必须是列表")
        return {}, []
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
    return catalog, entries


def check_support(problems: list[str]) -> None:
    for file_name in REQUIRED_SUPPORT_FILES:
        if not (SUPPORT_DIR / file_name).is_file():
            problems.append(f"ids/support/{file_name}: 旧 ID 共享内核/属性定义文件缺失")


def check_manifest(problems: list[str], catalog: dict[str, dict]) -> dict[str, int]:
    ids_files = sorted(p.name for p in IDS_DIR.glob("*.cs") if p.is_file())
    if ids_files != [MANIFEST_PATH.name]:
        extra = [name for name in ids_files if name != MANIFEST_PATH.name]
        for name in extra:
            problems.append(f"ids/{name}: 禁止保留逐 ID 壳文件，必须统一登记到 LegacyIdManifest.cs")
        if MANIFEST_PATH.name not in ids_files:
            problems.append("ids/LegacyIdManifest.cs: 生成清单缺失")
    if not MANIFEST_PATH.is_file():
        return {}
    code = MANIFEST_PATH.read_text(encoding="utf-8")
    if re.search(r"\bObjectId\b", code):
        problems.append("ids/LegacyIdManifest.cs: 旧字符串 ID 不得直接保存 ObjectId")
    for pattern, label in BANNED_RAW_SEMANTICS.items():
        if pattern in code:
            problems.append(
                f"ids/LegacyIdManifest.cs: 禁止复制{label}实现（发现 {pattern!r}），必须由生成模板委托共享内核"
            )
    entries = list(MANIFEST_ENTRY.finditer(code))
    manifest_names: set[str] = set()
    variant_counts: dict[str, int] = {variant: 0 for variant in sorted(ALLOWED_VARIANTS)}
    for match in entries:
        name = match.group("name")
        variant = match.group("variant")
        if name in manifest_names:
            problems.append(f"{name}: 生成清单重复登记")
        manifest_names.add(name)
        if variant not in ALLOWED_VARIANTS:
            problems.append(f"{name}: 非法生成形态 {variant!r}")
        else:
            variant_counts[variant] += 1
    for missing in sorted(set(catalog) - manifest_names):
        problems.append(f"{missing}: 目录存在但缺少生成清单条目")
    for extra in sorted(manifest_names - set(catalog)):
        problems.append(f"{extra}: 生成清单条目未在分层目录登记")
    return variant_counts


def check_generator(problems: list[str]) -> None:
    if not GENERATOR_SOURCE.is_file():
        problems.append("modules/generators/string_id_generator/StringIdGenerator.cs: 生成器源文件缺失")
        return
    if not GENERATOR_PROJECT.is_file():
        problems.append("modules/generators/string_id_generator/StringId.Generator.csproj: 生成器工程缺失")
    code = GENERATOR_SOURCE.read_text(encoding="utf-8")
    required_markers = (
        "[Generator]",
        "IIncrementalGenerator",
        "JoinCode.Abstractions.Ids.StringIdDefinitionAttribute",
        "StringIdValue.",
        "StringIdCore.",
        "StringIdJsonConverter<",
    )
    for marker in required_markers:
        if marker not in code:
            problems.append(f"StringIdGenerator.cs: 缺少必要生成标记 {marker!r}")
    for pattern, label in BANNED_RAW_SEMANTICS.items():
        if pattern in code:
            problems.append(f"StringIdGenerator.cs: 生成模板不得复制{label}实现（发现 {pattern!r}）")
    if re.search(r"\bObjectId\b", code):
        problems.append("StringIdGenerator.cs: 生成器不得耦合 ObjectId")
    if re.search(r"(?<!StringId)JsonConverter<", code):
        problems.append("StringIdGenerator.cs: 生成转换器必须继承 StringIdJsonConverter<T>，不得直连 JsonConverter<T>")
    if SHARED_PROJECT.is_file():
        project_text = SHARED_PROJECT.read_text(encoding="utf-8")
        if "string_id_generator/StringId.Generator.csproj" not in project_text:
            problems.append("Abstractions.Primitives.Shared.csproj: 未引用 StringId.Generator Analyzer")
        if 'OutputItemType="Analyzer"' not in project_text:
            problems.append("Abstractions.Primitives.Shared.csproj: StringId.Generator 必须作为 Analyzer 引用")
    else:
        problems.append("Abstractions.Primitives.Shared.csproj: 共享库工程不存在")


def main() -> int:
    problems: list[str] = []
    catalog, entries = check_catalog(problems)
    check_support(problems)
    variant_counts = check_manifest(problems, catalog)
    check_generator(problems)

    layer_counts = {layer: 0 for layer in ALLOWED_LAYERS}
    for item in entries:
        if isinstance(item, dict) and str(item.get("layer")) in ALLOWED_LAYERS:
            layer_counts[str(item["layer"])] += 1

    if problems:
        print(f"[FAIL] 旧 ID 分层门禁: {len(problems)} 项")
        for item in problems:
            print(f"  - {item}")
        return 1

    variant_summary = ", ".join(f"{name}={count}" for name, count in variant_counts.items() if count)
    print(
        "[OK] 旧 ID 分层门禁通过: "
        f"{len(catalog)} 个旧 ID（entity_boundary={layer_counts['entity_boundary']} / "
        f"external_protocol={layer_counts['external_protocol']} / local_key={layer_counts['local_key']}），"
        f"由 StringId.Generator 按 11 种生成形态统一生成（{variant_summary}），"
        "全部复用 StringIdValue/StringIdCore/StringIdJsonConverter 共享内核"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
