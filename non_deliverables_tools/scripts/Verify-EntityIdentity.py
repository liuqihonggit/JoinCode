#!/usr/bin/env python3
"""TASK399 门禁：唯一身份映射与实体 Registry 视图边界。

校验四件事：
1. 生产代码除 abstractions_entity 身份底座外，不得直接访问 ObjectIdManager，统一经 EntityResolver。
2. 生产代码不得再出现以 ObjectId 为键的 MapRegistry/SecondaryIndex 平行对象映射或索引。
3. 实体层不得手工写 Registry.Add/Registry.Remove 维护第二份对象映射。
4. 生产代码集合不得按值保存 Entity/PluginResourceBase 对象引用，只能保存 ObjectId 成员。

用法：
    python non_deliverables_tools/scripts/Verify-EntityIdentity.py
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ENTITY_ROOT = ROOT / "modules/abstractions/abstractions_entity"
ENTITY_BASE_REL = "modules/abstractions/abstractions_entity/core_entity/entity_base/"


def is_test_path(path: Path) -> bool:
    rel = path.relative_to(ROOT).as_posix().lower()
    if rel.startswith("test/") or "/tests/" in rel or "/_tests/" in rel:
        return True
    return any(seg.endswith("_tests") for seg in rel.split("/")[:-1])


def strip_comments(text: str) -> str:
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


def iter_prod_cs() -> list[Path]:
    files: list[Path] = []
    for path in (ROOT / "modules").rglob("*.cs"):
        if is_test_path(path):
            continue
        files.append(path)
    return files


def main() -> int:
    problems: list[str] = []
    scanned = 0
    for path in iter_prod_cs():
        rel = path.relative_to(ROOT).as_posix()
        code = strip_comments(path.read_text(encoding="utf-8"))
        scanned += 1

        if not rel.startswith(ENTITY_BASE_REL) and re.search(r"\bObjectIdManager\s*\.", code):
            problems.append(f"{rel}: 生产代码绕过 EntityResolver 直接访问 ObjectIdManager")

        if re.search(r"\b(?:MapRegistry|SecondaryIndex)\s*<\s*ObjectId\b", code):
            problems.append(f"{rel}: 使用以 ObjectId 为键的平行对象映射或次级索引")

        if re.search(
            r"\b(?:ImmutableHamT|Dictionary|ConcurrentDictionary|ConcurrentBag)\s*<[^>\n]*,\s*(?!TEntity\b)(?:Entity|[A-Za-z]+Entity|PluginResourceBase)\b",
            code,
        ):
            problems.append(f"{rel}: 集合按值保存 Entity 对象引用，应只存 ObjectId 成员")

        if rel.startswith(ENTITY_ROOT.relative_to(ROOT).as_posix() + "/") and not rel.startswith(ENTITY_BASE_REL):
            if re.search(r"\bRegistry\s*\.\s*(?:Add|Remove)\s*\(", code):
                problems.append(f"{rel}: 实体层手工维护 Registry 平行对象映射")

    if problems:
        print(f"[FAIL] 唯一身份映射门禁: {len(problems)} 项（扫描 {scanned} 个生产文件）")
        for item in problems:
            print(f"  - {item}")
        return 1

    print(f"[OK] 唯一身份映射门禁通过: 扫描 {scanned} 个生产文件，无绕过入口或平行对象映射")
    return 0


if __name__ == "__main__":
    sys.exit(main())
