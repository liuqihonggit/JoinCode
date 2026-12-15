#!/usr/bin/env python3
"""运行时错误词典门禁 — ADR 0213 组织层扩展。

对账 resources/errors/catalog.yaml 与 C# 枚举：
  1. schema_version 必须为 1；error_codes / tool_error_codes 两段非空；
  2. 每条必须有 code/name/title/cause/next_step，code 段内唯一；
  3. error_codes 的 (code, name) 必须与 ErrorCode 枚举 [EnumValue] 一一对应；
  4. tool_error_codes 的 (code, name) 必须与 ToolErrorCode 枚举 [EnumValue] 一一对应；
     不允许少项（枚举有码无说明）、多项（目录写了不存在的码）或名称漂移。

用法: python non_deliverables_tools/scripts/Verify-ErrorCatalog.py [--json]
退出码: 0 通过 / 1 有漂移。
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
CATALOG_FILE = REPO / "resources/errors/catalog.yaml"
ERROR_CODE_FILE = REPO / "modules/abstractions/abstractions_primitives_exceptions/src/ErrorCode.cs"
TOOL_ERROR_CODE_FILE = REPO / "modules/abstractions/abstractions_models/models/models_tools/ToolErrorCode.cs"
REQUIRED_FIELDS = ("code", "name", "title", "cause", "next_step")
SECTION_FIELDS = {"error_codes", "tool_error_codes"}


def fail(message: str) -> None:
    """打印失败原因并以退出码 1 结束。"""
    print(f"[FAIL] {message}")
    sys.exit(1)


def parse_catalog(text: str) -> dict[str, list[dict[str, str]]]:
    """极简解析固定结构：schema_version + 两个 `- code:` 序列段。"""
    result: dict[str, list[dict[str, str]]] = {s: [] for s in SECTION_FIELDS}
    schema_version: int | None = None
    current: str | None = None
    item: dict[str, str] | None = None
    for raw in text.splitlines():
        line = raw.rstrip()
        stripped = line.strip()
        if not stripped or stripped.startswith("#"):
            continue
        m = re.match(r"^schema_version:\s*(\d+)", stripped)
        if m:
            schema_version = int(m.group(1))
            continue
        m = re.match(r"^([a-z_]+):\s*$", line)
        if m and not line.startswith((" ", "\t")):
            if item is not None and current is not None:
                result[current].append(item)
                item = None
            current = m.group(1) if m.group(1) in SECTION_FIELDS else None
            continue
        if current is None:
            continue
        m = re.match(r"^\s+-\s+code:\s*(.+?)\s*$", line)
        if m:
            if item is not None:
                result[current].append(item)
            item = {"code": m.group(1).strip().strip('"\'')}
            continue
        if item is not None:
            m = re.match(r"^\s{4}([a-z_]+):\s*(.+?)\s*$", line)
            if m and m.group(1) in REQUIRED_FIELDS:
                item[m.group(1)] = m.group(2).strip().strip('"\'')
    if item is not None and current is not None:
        result[current].append(item)
    if schema_version != 1:
        fail("schema_version 必须为 1")
    return result


def parse_enum(path: pathlib.Path, enum_name: str) -> dict[str, str]:
    """从 C# 枚举源码提取 {EnumValue -> 成员名}。"""
    if not path.exists():
        fail(f"找不到枚举源码: {path}")
    text = path.read_text(encoding="utf-8")
    match = re.search(rf"public\s+enum\s+{enum_name}\s*\{{(?P<body>.*?)\n\}}", text, re.S)
    if not match:
        fail(f"无法解析 {enum_name} 枚举: {path}")
    pairs = re.findall(r'\[EnumValue\("([^"]+)"\)\]\s*([A-Za-z_][A-Za-z0-9_]*)', match.group("body"))
    if not pairs:
        fail(f"{enum_name} 枚举未解析到任何 [EnumValue] 成员: {path}")
    result: dict[str, str] = {}
    for code, member in pairs:
        if code in result:
            fail(f"{enum_name} 枚举 [EnumValue(\"{code}\")] 重复: {result[code]} / {member}")
        result[code] = member
    return result


def verify_section(section: str, entries: list[dict[str, str]], expected: dict[str, str]) -> None:
    """对账单段：字段完整、code 唯一、与枚举一一对应且名称一致。"""
    if not entries:
        fail(f"{section} 必须是非空列表")
    actual: dict[str, str] = {}
    for index, item in enumerate(entries):
        missing = [field for field in REQUIRED_FIELDS if not item.get(field)]
        if missing:
            fail(f"{section}[{index}]（{item.get('code', '?')}）缺少字段 {missing}")
        code, name = item["code"], item["name"]
        if code in actual:
            fail(f"{section} 中 code '{code}' 重复")
        actual[code] = name

    missing_codes = sorted(set(expected) - set(actual))
    extra_codes = sorted(set(actual) - set(expected))
    if missing_codes:
        fail(f"{section} 缺少枚举错误码的说明: {missing_codes}")
    if extra_codes:
        fail(f"{section} 含枚举未定义的错误码: {extra_codes}")
    drift = sorted(f"{code}: 目录={actual[code]} 枚举={expected[code]}" for code in expected if actual[code] != expected[code])
    if drift:
        fail(f"{section} 成员名与枚举不一致: {drift}")


def main() -> None:
    """执行全部检查。"""
    if not CATALOG_FILE.exists():
        fail(f"找不到错误词典: {CATALOG_FILE}")
    catalog = parse_catalog(CATALOG_FILE.read_text(encoding="utf-8"))
    error_codes = parse_enum(ERROR_CODE_FILE, "ErrorCode")
    tool_error_codes = parse_enum(TOOL_ERROR_CODE_FILE, "ToolErrorCode")
    verify_section("error_codes", catalog["error_codes"], error_codes)
    verify_section("tool_error_codes", catalog["tool_error_codes"], tool_error_codes)

    summary = (
        f"[OK] 错误词典通过：{len(error_codes)} 个 ErrorCode / "
        f"{len(tool_error_codes)} 个 ToolErrorCode"
    )
    if "--json" in sys.argv:
        print(json.dumps({
            "ok": True,
            "error_codes": len(error_codes),
            "tool_error_codes": len(tool_error_codes),
        }, ensure_ascii=False))
    else:
        print(summary)


if __name__ == "__main__":
    main()
