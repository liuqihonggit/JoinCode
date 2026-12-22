#!/usr/bin/env python3
"""DSG078 感知目录门禁 — 校验 YAML 目录、强类型常量、内嵌资源与工厂入口一致。

检查：
  yaml-schema    — providers/options/rules/experiments YAML 版本、唯一 ID、引用完整性；
  constants      — C# Perception*Ids 常量与 YAML 全量双向一致；
  embedded       — Brain.Query.csproj 内嵌四个 YAML 且 LogicalName 一一对应；
  experiments    — 变体权重/唯一性、optionOrder 必须是规则选项的完整排列；
  factory        — 每个 provider 在 PerceptionRuntimeFactory 中有构建器引用；
  literals       — token_budget 生产代码禁止裸写 provider/rule/option/experiment 字面量，必须引用 Perception*Ids 常量。

用法: python non_deliverables_tools/scripts/Verify-PerceptionCatalog.py
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

try:
    import yaml
except ImportError:
    print("[FAIL] 缺少 PyYAML：请先执行 python -m pip install pyyaml", file=sys.stderr)
    raise SystemExit(2)

ROOT = Path(__file__).resolve().parents[2]
CONFIG_DIR = ROOT / "resources/config/perception"
FEATURE_FLAG_ENUM = ROOT / "modules/abstractions/abstractions_primitives_shared/shared/JccFeatureFlag.cs"
CSPROJ = ROOT / "modules/cognition/brain_query/Brain.Query.csproj"
CONSTANTS_FILE = ROOT / "modules/abstractions/abstractions_primitives_interfaces/src/perception/PerceptionCatalogIds.cs"
FACTORY_FILE = ROOT / "modules/cognition/brain_query/query2/token_budget/perception/core/PerceptionRuntimeFactory.cs"
LITERAL_SCAN_ROOT = ROOT / "modules/cognition/brain_query/query2/token_budget"
RESOURCE_FILES = {
    "providers": ("providers.yaml", "JoinCode.Brain.Query.perception.providers.yaml"),
    "options": ("options.yaml", "JoinCode.Brain.Query.perception.options.yaml"),
    "rules": ("rules.yaml", "JoinCode.Brain.Query.perception.rules.yaml"),
    "experiments": ("experiments.yaml", "JoinCode.Brain.Query.perception.experiments.yaml"),
}


class Reporter:
    def __init__(self) -> None:
        self.failures: list[str] = []

    def ok(self, name: str, detail: str) -> None:
        print(f"[OK] {name}: {detail}")

    def fail(self, name: str, lines: list[str]) -> None:
        self.failures.extend(f"{name}: {line}" for line in lines)
        print(f"[FAIL] {name}: {len(lines)} 项")
        for line in lines:
            print(f"  - {line}")


def rel(path: Path) -> str:
    return path.relative_to(ROOT).as_posix()


def load_yaml(reporter: Reporter, key: str) -> dict | None:
    filename, _ = RESOURCE_FILES[key]
    path = CONFIG_DIR / filename
    if not path.is_file():
        reporter.fail("yaml-schema", [f"缺少 {rel(path)}"])
        return None
    try:
        data = yaml.safe_load(path.read_text(encoding="utf-8"))
    except yaml.YAMLError as exc:
        reporter.fail("yaml-schema", [f"{filename} 解析失败: {exc}"])
        return None
    if not isinstance(data, dict):
        reporter.fail("yaml-schema", [f"{filename} 根必须是映射"])
        return None
    if str(data.get("version")) != "1":
        reporter.fail("yaml-schema", [f"{filename} version 必须为 1"])
    return data


def parse_constants(reporter: Reporter) -> dict[str, dict[str, str]]:
    if not CONSTANTS_FILE.is_file():
        reporter.fail("constants", [f"缺少 {rel(CONSTANTS_FILE)}"])
        return {"providers": {}, "rules": {}, "options": {}, "experiments": {}, "variants": {}}
    text = CONSTANTS_FILE.read_text(encoding="utf-8")
    classes = {
        "providers": "PerceptionProviderIds",
        "rules": "PerceptionRuleIds",
        "options": "PerceptionOptionIds",
        "experiments": "PerceptionExperimentIds",
        "variants": "PerceptionExperimentVariants",
    }
    result: dict[str, dict[str, str]] = {}
    for key, class_name in classes.items():
        match = re.search(rf"class\s+{class_name}\s*\{{(.*?)\n\}}", text, re.S)
        if not match:
            reporter.fail("constants", [f"缺少常量类 {class_name}"])
            result[key] = {}
            continue
        result[key] = dict(re.findall(r'public\s+const\s+string\s+(\w+)\s*=\s*"([^"]+)"', match.group(1)))
    return result


def check_constants(reporter: Reporter, constants: dict[str, dict[str, str]], actual: dict[str, set[str]]) -> None:
    errors: list[str] = []
    for key in ("providers", "rules", "options", "experiments", "variants"):
        declared, used = set(constants[key].values()), actual[key]
        if not declared:
            errors.append(f"{key} 常量集合为空")
        for item in sorted(used - declared):
            errors.append(f"{key} YAML 中 '{item}' 没有对应 C# 常量")
        for item in sorted(declared - used):
            errors.append(f"{key} C# 常量 '{item}' 在 YAML 中不存在")
    if errors:
        reporter.fail("constants", errors)
    else:
        reporter.ok("constants", "provider/rule/option/experiment/variant 常量与 YAML 双向一致")


def check_embedded(reporter: Reporter) -> None:
    if not CSPROJ.is_file():
        reporter.fail("embedded", [f"缺少 {rel(CSPROJ)}"])
        return
    text = CSPROJ.read_text(encoding="utf-8")
    expected = [f'resources/config/perception/{filename}" LogicalName="{logical}"' for filename, logical in RESOURCE_FILES.values()]
    missing = [item.split('"')[0] for item in expected if item not in text]
    if missing:
        reporter.fail("embedded", [f"csproj 缺少内嵌资源: {', '.join(missing)}"])
    else:
        reporter.ok("embedded", "Brain.Query.csproj 内嵌 4 个感知 YAML 且 LogicalName 一致")


def check_schema(reporter: Reporter, docs: dict[str, dict | None]) -> tuple[list[str], list[str]]:
    errors: list[str] = []
    providers = docs.get("providers", {}).get("providers", []) if docs.get("providers") else []
    options = docs.get("options", {}).get("options", []) if docs.get("options") else []
    rules = docs.get("rules", {}).get("rules", []) if docs.get("rules") else []
    experiments = docs.get("experiments", {}).get("experiments", []) if docs.get("experiments") else []
    for name, items in (("providers", providers), ("options", options), ("rules", rules), ("experiments", experiments)):
        if not isinstance(items, list) or not items:
            errors.append(f"{name} 必须是非空列表")

    option_ids: set[str] = set()
    for option in options or []:
        oid = option.get("id") if isinstance(option, dict) else None
        if not oid:
            errors.append("options 条目缺少 id")
        elif oid in option_ids:
            errors.append(f"options 重复 id: {oid}")
        else:
            option_ids.add(oid)
        if isinstance(option, dict) and option.get("risk") not in (None, "ReadOnly", "Mutating", "HighRisk"):
            errors.append(f"option {oid} risk 非法: {option.get('risk')}")

    enum_members: set[str] = set()
    if FEATURE_FLAG_ENUM.is_file():
        enum_text = FEATURE_FLAG_ENUM.read_text(encoding="utf-8")
        enum_match = re.search(r"enum\s+JccFeatureFlag\s*\{(.*?)\n\}", enum_text, re.S)
        if enum_match:
            enum_members = set(re.findall(r"^\s*([A-Za-z_]\w*)\s*,", enum_match.group(1), re.M))

    rule_options: dict[str, list[str]] = {}
    seen_rules: set[str] = set()
    for rule in rules or []:
        rid = rule.get("id") if isinstance(rule, dict) else None
        if not rid:
            errors.append("rules 条目缺少 id")
            continue
        if rid in seen_rules:
            errors.append(f"rules 重复 id: {rid}")
        seen_rules.add(rid)
        ropts = rule.get("options", [])
        if not isinstance(ropts, list):
            errors.append(f"rule {rid} options 必须是列表")
            ropts = []
        rule_options[rid] = ropts
        for oid in ropts:
            if oid not in option_ids:
                errors.append(f"rule {rid} 引用未登记选项: {oid}")
        default = rule.get("defaultOption", "")
        if ropts and default not in ropts:
            errors.append(f"rule {rid} defaultOption 不在 options 内: {default}")
        if not ropts and default:
            errors.append(f"rule {rid} 无选项但声明 defaultOption: {default}")

    orders: list[int] = []
    seen_providers: set[str] = set()
    for provider in providers or []:
        pid = provider.get("id") if isinstance(provider, dict) else None
        if not pid:
            errors.append("providers 条目缺少 id")
            continue
        if pid in seen_providers:
            errors.append(f"providers 重复 id: {pid}")
        seen_providers.add(pid)
        order = provider.get("order")
        if not isinstance(order, int):
            errors.append(f"provider {pid} order 必须是整数")
        else:
            orders.append(order)
        flag = provider.get("featureFlag", "")
        if flag and flag not in enum_members:
            errors.append(f"provider {pid} 引用未登记 JccFeatureFlag 枚举成员: {flag}")
    if len(orders) != len(set(orders)):
        errors.append("providers order 存在重复")

    seen_experiments: set[str] = set()
    for experiment in experiments or []:
        eid = experiment.get("id") if isinstance(experiment, dict) else None
        if not eid:
            errors.append("experiments 条目缺少 id")
            continue
        if eid in seen_experiments:
            errors.append(f"experiments 重复 id: {eid}")
        seen_experiments.add(eid)
        rid = experiment.get("ruleId")
        if rid not in rule_options:
            errors.append(f"experiment {eid} 引用未登记规则: {rid}")
        variants = experiment.get("variants", [])
        if not isinstance(variants, list) or len(variants) < 2:
            errors.append(f"experiment {eid} 至少需要 2 个变体")
            continue
        variant_ids: set[str] = set()
        for variant in variants:
            vid = variant.get("id") if isinstance(variant, dict) else None
            if not vid:
                errors.append(f"experiment {eid} 变体缺少 id")
                continue
            if vid in variant_ids:
                errors.append(f"experiment {eid} 变体重复: {vid}")
            variant_ids.add(vid)
            weight = variant.get("weight")
            if not isinstance(weight, int) or weight <= 0:
                errors.append(f"experiment {eid} 变体 {vid} weight 必须是正整数")
            option_order = variant.get("optionOrder")
            if option_order:
                base = rule_options.get(rid, [])
                if len(option_order) != len(base) or set(option_order) != set(base):
                    errors.append(f"experiment {eid} 变体 {vid} optionOrder 必须是规则 {rid} 选项的完整排列")

    if errors:
        reporter.fail("yaml-schema", errors)
    else:
        reporter.ok("yaml-schema", f"providers={len(providers or [])}, options={len(options or [])}, rules={len(rules or [])}, experiments={len(experiments or [])}")
    return [str(item.get("id")) for item in providers or [] if isinstance(item, dict)], [str(item.get("id")) for item in experiments or [] if isinstance(item, dict)]


def check_factory(reporter: Reporter, provider_ids: list[str], provider_constants: dict[str, str]) -> None:
    if not FACTORY_FILE.is_file():
        reporter.fail("factory", [f"缺少 {rel(FACTORY_FILE)}"])
        return
    text = FACTORY_FILE.read_text(encoding="utf-8")
    missing: list[str] = []
    for pid in provider_ids:
        const_names = [name for name, value in provider_constants.items() if value == pid]
        matched = any(f"PerceptionProviderIds.{name}" in text for name in const_names)
        if not matched:
            missing.append(pid)
    if missing:
        reporter.fail("factory", [f"factory 未引用 provider 常量构建器: {', '.join(missing)}"])
    else:
        reporter.ok("factory", f"{len(provider_ids)} 个 provider 均在 PerceptionRuntimeFactory 中有常量构建器映射")


def _code_string_literals(text: str) -> list[tuple[int, str]]:
    """提取 C# 字符串字面量（跳过 // 与 /* */ 注释），返回 (行号, 内容)。"""
    literals: list[tuple[int, str]] = []
    i = 0
    n = len(text)
    line = 1
    while i < n:
        if text.startswith("//", i):
            end = text.find("\n", i)
            i = n if end < 0 else end
            continue
        if text.startswith("/*", i):
            end = text.find("*/", i + 2)
            chunk = text[i:] if end < 0 else text[i:end + 2]
            line += chunk.count("\n")
            i = n if end < 0 else end + 2
            continue
        ch = text[i]
        if ch == "\n":
            line += 1
            i += 1
            continue
        if ch != '"':
            i += 1
            continue
        start_line = line
        verbatim = i > 0 and text[i - 1] == "@"
        j = i + 1
        buf: list[str] = []
        while j < n:
            cur = text[j]
            if cur == "\\" and j + 1 < n:
                buf.append(text[j + 1])
                j += 2
                continue
            if cur == '"':
                if verbatim and j + 1 < n and text[j + 1] == '"':
                    buf.append('"')
                    j += 2
                    continue
                break
            if cur == "\n":
                line += 1
            buf.append(cur)
            j += 1
        literals.append((start_line, "".join(buf)))
        i = j + 1
    return literals


def check_catalog_literals(reporter: Reporter, actual: dict[str, set[str]]) -> None:
    """生产代码只能通过 Perception*Ids 常量引用目录 key，禁止裸写字面量（JCC-A / 唯一标记）。"""
    if not LITERAL_SCAN_ROOT.is_dir():
        reporter.fail("literals", [f"缺少扫描目录 {rel(LITERAL_SCAN_ROOT)}"])
        return
    catalog_ids = set().union(*(actual[key] for key in ("providers", "rules", "options", "experiments")))
    offenders: list[str] = []
    for path in sorted(LITERAL_SCAN_ROOT.rglob("*.cs")):
        parts = set(path.parts)
        if "bin" in parts or "obj" in parts:
            continue
        for line_no, value in _code_string_literals(path.read_text(encoding="utf-8")):
            if value in catalog_ids:
                offenders.append(f"{rel(path)}:{line_no} 裸写字面量 \"{value}\"")
    if offenders:
        reporter.fail("literals", offenders[:20] + ([f"… 共 {len(offenders)} 处"] if len(offenders) > 20 else []))
    else:
        reporter.ok("literals", "token_budget 生产代码未裸写 provider/rule/option/experiment 目录字面量")


def main() -> int:
    reporter = Reporter()
    docs = {key: load_yaml(reporter, key) for key in RESOURCE_FILES}
    provider_ids, _ = check_schema(reporter, docs)
    constants = parse_constants(reporter)

    providers = docs.get("providers", {}).get("providers", []) if docs.get("providers") else []
    options = docs.get("options", {}).get("options", []) if docs.get("options") else []
    rules = docs.get("rules", {}).get("rules", []) if docs.get("rules") else []
    experiments = docs.get("experiments", {}).get("experiments", []) if docs.get("experiments") else []
    variants = [
        variant.get("id") for experiment in experiments or [] if isinstance(experiment, dict)
        for variant in experiment.get("variants", []) if isinstance(variant, dict)
    ]
    actual = {
        "providers": {str(item.get("id")) for item in providers or [] if isinstance(item, dict) and item.get("id")},
        "rules": {str(item.get("id")) for item in rules or [] if isinstance(item, dict) and item.get("id")},
        "options": {str(item.get("id")) for item in options or [] if isinstance(item, dict) and item.get("id")},
        "experiments": {str(item.get("id")) for item in experiments or [] if isinstance(item, dict) and item.get("id")},
        "variants": {str(item) for item in variants if item},
    }
    check_constants(reporter, constants, actual)
    check_embedded(reporter)
    check_factory(reporter, provider_ids, constants["providers"])
    check_catalog_literals(reporter, actual)
    if reporter.failures:
        print(f"[FAIL] 感知目录门禁失败: {len(reporter.failures)} 项")
        return 1
    print("[OK] 感知目录门禁全部通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())