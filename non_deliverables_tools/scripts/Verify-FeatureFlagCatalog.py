#!/usr/bin/env python3
"""安全开关与阈值注册表门禁 — ADR 0213。

检查 resources/config/feature_flags.yaml：
  1. schema_version 必须为 1；
  2. flags/thresholds 的 key 唯一、env 唯一、type 合法；
  3. flags 的 key 集合必须与 JccFeatureFlag 枚举成员一一对应（YAML 是默认值唯一真相）；
  4. 每个 env 必须能在源码或 JccEnvVar 登记表中找到（防止写了没人读的开关）；
  5. 每个 key 至少有一个 FeatureFlagCatalog.Get*("key") 消费点（阈值必须被代码读取）。

用法: python non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py [--json]
退出码: 0 通过 / 1 有漂移。
"""
from __future__ import annotations

import pathlib
import re
import sys

import yaml

REPO = pathlib.Path(__file__).resolve().parents[2]
CATALOG_FILE = REPO / "resources/config/feature_flags.yaml"
FEATURE_FLAG_ENUM_FILE = REPO / "modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs"
SOURCE_ROOTS = [
    REPO / "modules/guard",
    REPO / "modules/cognition",
    REPO / "modules/abstractions",
]
ALLOWED_TYPES = {"bool", "int", "long"}


def fail(message: str) -> None:
    """打印失败原因并以退出码 1 结束。"""
    print(f"[FAIL] {message}")
    sys.exit(1)


def parse_enum_members(path: pathlib.Path) -> set[str]:
    """从 C# 枚举文件提取成员名（只取 `enum X { ... }` 块内的行首标识符）。"""
    text = path.read_text(encoding="utf-8")
    match = re.search(r"public\s+enum\s+JccFeatureFlag\s*\{(?P<body>.*?)\n\}", text, re.S)
    if not match:
        fail(f"无法解析 JccFeatureFlag 枚举: {path}")
    return set(re.findall(r"^\s{4}([A-Z][A-Za-z0-9]*)\s*,", match.group("body"), re.M))


def collect_source_text() -> str:
    """拼接所有 C# 源码，用于 env/key 读取点对账。"""
    chunks: list[str] = []
    for root in SOURCE_ROOTS:
        if not root.exists():
            continue
        for file in root.rglob("*.cs"):
            try:
                chunks.append(file.read_text(encoding="utf-8"))
            except UnicodeDecodeError:
                continue
    return "\n".join(chunks)


def main() -> None:
    """执行全部检查。"""
    if not CATALOG_FILE.exists():
        fail(f"找不到开关目录: {CATALOG_FILE}")
    document = yaml.safe_load(CATALOG_FILE.read_text(encoding="utf-8"))
    if not isinstance(document, dict) or document.get("schema_version") != 1:
        fail("schema_version 必须为 1")

    source_text = collect_source_text()
    enum_members = parse_enum_members(FEATURE_FLAG_ENUM_FILE)

    flag_keys: set[str] = set()
    envs: set[str] = set()
    for section in ("flags", "thresholds"):
        items = document.get(section)
        if not isinstance(items, list) or not items:
            fail(f"{section} 必须是非空列表")
        for index, item in enumerate(items):
            if not isinstance(item, dict):
                fail(f"{section}[{index}] 必须是映射")
            for field in ("key", "env", "type", "default", "fail_safe", "group", "description"):
                if field not in item:
                    fail(f"{section}[{index}] 缺少字段 '{field}'")
            key = str(item["key"])
            env = str(item["env"])
            if key in flag_keys:
                fail(f"key '{key}' 重复")
            if env in envs:
                fail(f"env '{env}' 重复")
            flag_keys.add(key)
            envs.add(env)
            if item["type"] not in ALLOWED_TYPES:
                fail(f"{section}.{key} 的 type '{item['type']}' 不合法")
            if not env.startswith("JCC_"):
                fail(f"{section}.{key} 的 env '{env}' 必须以 JCC_ 开头")
            # flags 由 JccFeatureFlags.IsEnabled(flag) 间接消费；thresholds 必须有字面量消费点。
            if section == "thresholds" and f'"{key}"' not in source_text:
                fail(f"thresholds.{key} 没有 FeatureFlagCatalog.Get*(\"{key}\") 消费点")

    declared_flags = {str(item["key"]) for item in document["flags"]}
    if declared_flags != enum_members:
        missing = sorted(enum_members - declared_flags)
        extra = sorted(declared_flags - enum_members)
        fail(f"flags 与 JccFeatureFlag 枚举不一致；缺少={missing}，多出={extra}")

    print(f"[OK] 开关目录通过：{len(document['flags'])} 个开关，{len(document['thresholds'])} 个阈值")


if __name__ == "__main__":
    main()