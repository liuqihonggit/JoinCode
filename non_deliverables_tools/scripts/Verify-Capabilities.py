#!/usr/bin/env python3
"""能力/插件清单一致性门禁（TASK169 P4）。

校验四份事实必须互相闭合，任何一处单边修改都要红：
  1. resources/composition/capabilities.yaml 的能力 id
     ↔ CapabilityNodes 生成常量 ↔ profile base.yaml 的 capabilities 消费点
  2. capabilities.yaml 的 context 字段必须是 EngineServiceContext 的真实属性
  3. capabilities.yaml 的 plugin 字段必须指向 plugins.yaml 已登记的插件
  4. plugins.yaml 的插件 id/type ↔ CapabilityPluginCatalog.cs 的静态工厂（双向）
  5. capabilities.yaml 的 services 绑定：必须出现在 `--dump-nodes --json` 的 parts.services（编译期零件目录）

用法: python non_deliverables_tools/scripts/Verify-Capabilities.py
退出码: 0 全通过 / 1 有漂移。
"""
from __future__ import annotations

import json
import pathlib
import re
import subprocess
import sys

import yaml

REPO = pathlib.Path(__file__).resolve().parents[2]
CAPABILITY_YAML = REPO / "resources/composition/capabilities.yaml"
PLUGIN_YAML = REPO / "resources/composition/plugins.yaml"
CAPABILITY_NODES = REPO / "modules/composition/composition/node_registry/capability/CapabilityNodes.cs"
CONTEXT_CS = REPO / "modules/apps/engine/session/EngineServiceContext.cs"
CATALOG_CS = REPO / "modules/apps/engine/app/modules/CapabilityPluginCatalog.cs"
BASE_PROFILE = REPO / "resources/profiles/base.yaml"
JCC = REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"


def fail(message: str) -> None:
    """打印失败原因并以退出码 1 结束 — 与既有门禁脚本保持同一口径。"""
    print(f"[FAIL] {message}")
    sys.exit(1)


def load_yaml(path: pathlib.Path) -> dict:
    """读取 YAML，解析失败直接判红（不允许门禁在坏数据上继续）。"""
    try:
        return yaml.safe_load(path.read_text(encoding="utf-8")) or {}
    except yaml.YAMLError as ex:
        fail(f"{path.relative_to(REPO)} 解析失败: {ex}")


def parse_capability_nodes() -> set[str]:
    """从生成的 CapabilityNodes.g.cs 提取能力节点常量值（YAML 是唯一真相）。

    生成物存在时做第二重对账；尚未构建时退化为 YAML 自身并打印 SKIP。
    """
    generated = sorted(
        REPO.glob("artifacts/obj/Composition/*/net10.0/generated/**/GeneratedCapabilityNodes.g.cs"),
        key=lambda p: p.stat().st_mtime,
        reverse=True,
    )
    if not generated:
        print("[SKIP] 未找到 GeneratedCapabilityNodes.g.cs（先构建 Composition）；能力常量由编译期生成器保证")
        return {p.get("id") for p in load_yaml(CAPABILITY_YAML).get("capabilities") or []}

    text = generated[0].read_text(encoding="utf-8-sig")
    values = set(re.findall(r'public const string \w+ = "([^"]+)";', text))
    values.discard("capabilities")
    return values


def parse_context_properties() -> set[str]:
    """从 EngineServiceContext.cs 提取属性名（受能力门控的字段必须真实存在）。"""
    text = CONTEXT_CS.read_text(encoding="utf-8")
    # 同时识别自动属性与表达式转发属性（Core.X => 形式）——两者都是真实公开属性。
    return set(re.findall(r"public\s+[\w\.<>?,\s]+?\s(\w+)\s*(?:\{\s*get;\s*init;\s*\}|=>)", text))


def parse_catalog() -> dict[str, str]:
    """从生成的 CapabilityPluginCatalog.g.cs 提取 id → type（YAML 是唯一真相）。

    生成器由 plugins.yaml 驱动：类型拼错在编译期报 JCCGEN004，因此生成物存在时
    这里是第二重对账；尚未构建时退化为「以 YAML 自身为基准」，并打印 SKIP 提示。
    """
    generated = sorted(
        REPO.glob("artifacts/obj/JoinCode.Engine/*/net10.0/generated/**/GeneratedPluginCatalog.g.cs"),
        key=lambda p: p.stat().st_mtime,
        reverse=True,
    )
    if not generated:
        print("[SKIP] 未找到 GeneratedPluginCatalog.g.cs（先构建 JoinCode.Engine）；插件目录由编译期生成器保证")
        return {p.get("id"): p.get("type") for p in load_yaml(PLUGIN_YAML).get("plugins") or []}

    text = generated[0].read_text(encoding="utf-8-sig")
    matches = re.finditer(r'\["([^"]+)"\] = new\(' , text)
    catalog: dict[str, str] = {}
    for match in matches:
        block = text[match.start():match.start() + 400]
        id_match = re.search(r'\["([^"]+)"\] = new\(\s*"([^"]+)",\s*"([^"]+)"', block)
        if id_match:
            catalog[id_match.group(2)] = id_match.group(3)
    return catalog


def load_profile_capability_nodes() -> set[str]:
    """跨 base.yaml 与其 includes-files 分片收集 capabilities 消费点节点。

    P0 起 profile 按域分片（ADR 0178 D2），capabilities 消费点落在 base/tools.yaml；
    只读 base.yaml 会把整份能力清单误判成「profile 没有声明」。
    """
    base = load_yaml(BASE_PROFILE)
    files = [BASE_PROFILE]
    for relative in base.get("includes-files") or []:
        fragment = REPO / "resources/profiles" / relative
        if not fragment.exists():
            fail(f"base.yaml 的 includes-files 指向不存在的分片: {relative}")
        files.append(fragment)

    ids: set[str] = set()
    for path in files:
        consumers = load_yaml(path).get("consumers") or {}
        config = consumers.get("capabilities") or {}
        nodes = config.get("nodes") if isinstance(config, dict) else config
        for node in nodes or []:
            if isinstance(node, dict) and node.get("id"):
                ids.add(node["id"])
    return ids


def load_service_ids_from_dump() -> set[str] | None:
    """用 `--dump-nodes --json` 的 parts.services 校验服务零件是否真实存在。

    P2 的服务清单 `default: enabled + parts: []` 只写例外，无法从 YAML 反推全集；
    编译期零件目录（P0 生成）才是「YAML 里写的 service/IXxx 有没有实现」的判据。
    jcc.exe 不存在时返回 None（由调用方打 SKIP）。
    """
    if not JCC.exists():
        return None
    proc = subprocess.run(
        [str(JCC), "--dump-nodes", "--json"],
        capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60,
    )
    if proc.returncode != 0:
        fail(f"jcc --dump-nodes --json 退出码 {proc.returncode}: {proc.stderr[-500:]}")
    try:
        report = json.loads(proc.stdout)
    except json.JSONDecodeError as ex:
        fail(f"dump 输出不是合法 JSON: {ex}")
    return {service["id"] for service in (report.get("parts") or {}).get("services") or []}


def main() -> int:
    for path in (CAPABILITY_YAML, PLUGIN_YAML, CAPABILITY_NODES, CONTEXT_CS, CATALOG_CS, BASE_PROFILE):
        if not path.exists():
            fail(f"缺少文件: {path.relative_to(REPO)}")

    capabilities = load_yaml(CAPABILITY_YAML).get("capabilities") or []
    plugins = load_yaml(PLUGIN_YAML).get("plugins") or []
    node_ids = parse_capability_nodes()
    context_fields = parse_context_properties()
    catalog = parse_catalog()

    capability_ids = [c.get("id") for c in capabilities]
    if len(capability_ids) != len(set(capability_ids)):
        fail("capabilities.yaml 存在重复能力 id")
    capability_set = set(capability_ids)

    # 1. capabilities.yaml ↔ CapabilityNodes ↔ profile capabilities
    missing_nodes = sorted(capability_set - node_ids)
    if missing_nodes:
        fail(f"capabilities.yaml 声明了没有节点的能力: {', '.join(missing_nodes)}；"
             "处置: 在 CapabilityNodes 注册节点，或从清单删除。")
    node_without_yaml = sorted(node_ids - capability_set)
    if node_without_yaml:
        fail(f"CapabilityNodes 有节点但 capabilities.yaml 未登记: {', '.join(node_without_yaml)}；"
             "处置: 补进 capabilities.yaml（否则插件/上下文门控无法从 YAML 看出）。")

    profile_caps = load_profile_capability_nodes()
    if profile_caps != capability_set:
        fail("profile capabilities 消费点（含分片）与 capabilities.yaml 不一致: "
             f"profile-only={sorted(profile_caps - capability_set)} "
             f"yaml-only={sorted(capability_set - profile_caps)}")

    # 2. context 字段必须真实存在
    for capability in capabilities:
        for field in capability.get("context") or []:
            if field not in context_fields:
                fail(f"能力 '{capability.get('id')}' 的 context 字段 '{field}' 不是 "
                     "EngineServiceContext 的公开属性")

    # 3/4. 能力 ↔ 插件 ↔ 工厂 双向一致
    plugin_ids = [p.get("id") for p in plugins]
    if len(plugin_ids) != len(set(plugin_ids)):
        fail("plugins.yaml 存在重复插件 id")
    plugin_set = set(plugin_ids)
    yaml_types = {p.get("id"): p.get("type") for p in plugins}

    if plugin_set != set(catalog):
        fail("plugins.yaml ↔ CapabilityPluginCatalog 不一致: "
             f"yaml-only={sorted(plugin_set - set(catalog))} "
             f"catalog-only={sorted(set(catalog) - plugin_set)}；"
             "处置: 两边双向补齐（YAML 声明必须有工厂，工厂必须有声明）。")
    for plugin_id, type_name in sorted(yaml_types.items()):
        if catalog[plugin_id] != type_name:
            fail(f"插件 '{plugin_id}' 的 type 对不上: yaml={type_name} catalog={catalog[plugin_id]}")

    for plugin in plugins:
        gate = plugin.get("capability")
        if gate and gate not in capability_set:
            fail(f"插件 '{plugin.get('id')}' 的门控能力 '{gate}' 不在 capabilities.yaml")
        if plugin.get("required") and plugin.get("id") not in catalog:
            fail(f"required 插件 '{plugin.get('id')}' 没有实现工厂")
        if plugin.get("load") not in (None, "background", "foreground", "ondemand"):
            fail(f"插件 '{plugin.get('id')}' 的 load 值非法: {plugin.get('load')}")

    for capability in capabilities:
        referenced = capability.get("plugin")
        if referenced and referenced not in plugin_set:
            fail(f"能力 '{capability.get('id')}' 声明的插件 '{referenced}' 未在 plugins.yaml 登记")

    # 5. services 绑定对照编译期零件目录（P0/P2 已交付：dump 的 parts.services 是唯一判据）
    bound = sorted({s for c in capabilities for s in (c.get("services") or [])})
    if bound:
        service_ids = load_service_ids_from_dump()
        if service_ids is None:
            print("[SKIP] 找不到 jcc.exe（先构建 modules/apps/cli），services 绑定未校验")
        else:
            missing_services = sorted(set(bound) - service_ids)
            if missing_services:
                fail(f"services 绑定在编译期零件目录中不存在: {', '.join(missing_services)}；"
                     "处置: 修正 capabilities.yaml 的 service partId，或补齐对应 [Register]。")

    gated = sum(1 for p in plugins if p.get("capability"))
    print(f"[OK] 能力/插件清单一致: capabilities={len(capabilities)} "
          f"plugins={len(plugins)} gated={gated} catalog={len(catalog)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
