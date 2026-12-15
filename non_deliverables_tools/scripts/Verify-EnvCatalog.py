#!/usr/bin/env python3
"""环境变量语义词典门禁 — ADR 0213 组织层扩展。

校验 resources/config/env_catalog.yaml：
  1. 字段完整（name/category/audience/description），name 唯一；
  2. audience 仅允许 user/diagnostic/internal/test；
  3. 与 Gen-UserReferenceDocs.load_env_vars() 扫出的源码读取集合一一对应
     （缺登记 / 多条登记均判红），防止源码新增环境变量绕过词典。

用法: python non_deliverables_tools/scripts/Verify-EnvCatalog.py
退出码: 0 通过；1 失败。
"""
from __future__ import annotations

import importlib.util
import sys
from pathlib import Path

import yaml

REPO = Path(__file__).resolve().parents[2]
CATALOG = REPO / "resources/config/env_catalog.yaml"
GEN_SCRIPT = REPO / "non_deliverables_tools/scripts/Gen-UserReferenceDocs.py"
REQUIRED = ("name", "category", "audience", "description")
AUDIENCES = ("user", "diagnostic", "internal", "test")


def load_gen_module():
    spec = importlib.util.spec_from_file_location("gen_user_reference_docs", GEN_SCRIPT)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"无法加载 {GEN_SCRIPT}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def main() -> int:
    errors: list[str] = []
    try:
        data = yaml.safe_load(CATALOG.read_text(encoding="utf-8"))
    except Exception as exc:  # noqa: BLE001
        print(f"[FAIL] 环境变量词典 YAML 解析失败: {exc}")
        return 1
    if not isinstance(data, dict) or data.get("schema_version") != 1:
        errors.append("schema_version 必须为 1")
    entries = data.get("env_vars") if isinstance(data, dict) else None
    if not isinstance(entries, list) or not entries:
        errors.append("env_vars 必须是非空列表")
        entries = []

    catalog: dict[str, dict] = {}
    for index, entry in enumerate(entries, start=1):
        if not isinstance(entry, dict):
            errors.append(f"第 {index} 项不是映射")
            continue
        missing = [field for field in REQUIRED if not str(entry.get(field, "")).strip()]
        if missing:
            errors.append(f"第 {index} 项缺字段: {', '.join(missing)}")
            continue
        name = str(entry["name"]).strip()
        if name in catalog:
            errors.append(f"重复变量: {name}")
        if entry["audience"] not in AUDIENCES:
            errors.append(f"{name}: audience 非法 '{entry['audience']}'（允许 {', '.join(AUDIENCES)}）")
        catalog[name] = entry

    source = load_gen_module().load_env_vars()
    missing = sorted(set(source) - set(catalog))
    extra = sorted(set(catalog) - set(source))
    if missing:
        errors.append(f"源码读取但词典未登记（{len(missing)}）: {', '.join(missing)}")
    if extra:
        errors.append(f"词典登记但源码无读取（{len(extra)}）: {', '.join(extra)}")

    if errors:
        print(f"[FAIL] 环境变量词典校验失败（{len(errors)} 项）:")
        for error in errors:
            print(f"  - {error}")
        return 1
    counts = {key: sum(1 for item in catalog.values() if item["audience"] == key) for key in AUDIENCES}
    print(
        f"[OK] 环境变量词典通过：{len(catalog)} 项"
        f"（用户 {counts['user']} / 诊断 {counts['diagnostic']} / 内部 {counts['internal']} / 测试 {counts['test']}）"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
