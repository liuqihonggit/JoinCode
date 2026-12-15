#!/usr/bin/env python3
"""数值常量分类台账门禁 — ADR 0213 阶段三。

可调参数进 `resources/config/feature_flags/ 分域目录` 的 parameters 段之后，
仍然留在 C# 里的数值 const 必须有明确归类（为什么不能/不应运行期可调）。
本脚本扫描生产代码里的数值常量和台账对账：

  1. 扫描到的每个数值常量都必须在台账中（file + name），否则 `[FAIL]` 并提示
     「迁入 feature_flags 分域目录 parameters，或在台账登记分类与原因」；
  2. 台账中类型与源码不一致、分类非法或为 `unclassified` 均 `[FAIL]`；
  3. 台账里已不存在的条目（已迁移/已删除）视为过期，`[FAIL]` 要求清理。

与其余门禁一致：零第三方依赖（只用标准库），30 秒内结束。
严禁把它当成「自动豁免」—— `--write` 只清理过期条目，新增常量一律标为
`unclassified` 并继续判红，必须由人写清归类理由。

用法:
  python non_deliverables_tools/scripts/Verify-ConstClassification.py
  python non_deliverables_tools/scripts/Verify-ConstClassification.py --write   # 刷新台账（新增标 unclassified）
  python non_deliverables_tools/scripts/Verify-ConstClassification.py --json
退出码: 0 通过 / 1 有漂移、未分类或过期条目。
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
LEDGER = REPO / "non_deliverables_tools/scripts/const-classification-ledger.json"
ROOTS = [REPO / "modules", REPO / "native_tui", REPO / "native_gui"]
SKIP_MARKERS = ("/obj/", "/bin/", "_tests", ".Tests", "/test/", "/tests/", ".g.cs", ".del")
NUMERIC_TYPES = {"int", "long", "double", "float", "decimal", "uint", "ulong", "short", "byte", "sbyte", "ushort"}
CATEGORIES = {
    "compiletime": "C# 编译期约束（默认参数值 / 特性参数 / 数组尺寸 / 模式匹配 / 链式 const 引用）—— 技术上无法改为运行时读取",
    "local": "方法内局部常量（含生成器内局部常量）—— 作用域局部，不是全局可调参数",
    "unreachable": "依赖边界 —— 独立工具节点 / 顶层语句程序 / 上游程序集，无法引用参数目录程序集（native_tui 走本地 tui_params.yml；native_gui 已接入主目录）",
    "internal": "内部实现常量 —— 协议码 / Win32 魔数 / 算法与显示参数 / 业务默认值等，不是运行期可调项",
    "unclassified": "尚未归类（必须人工归类后才能通过）",
}

DECL_RE = re.compile(
    r"^\s*(?:(?:public|internal|private|protected)\s+)*(?:static\s+)?const\s+"
    r"(?P<type>int|long|double|float|decimal|uint|ulong|short|byte|sbyte|ushort)\s+"
    r"(?P<rest>[^;]+);",
)


def split_declarators(rest: str) -> list[str]:
    """按顶层逗号拆一条 const 语句的多个 declarator（kib = ..., mib = ...）。"""
    parts: list[str] = []
    depth = 0
    cur: list[str] = []
    for ch in rest:
        if ch in "([{":
            depth += 1
        elif ch in ")]}":
            depth = max(0, depth - 1)
        if ch == "," and depth == 0:
            parts.append("".join(cur))
            cur = []
            continue
        cur.append(ch)
    parts.append("".join(cur))
    return parts


def scan_consts() -> dict[str, dict[str, str]]:
    """扫描生产代码数值常量，返回 {rel_file: {name: type}}。"""
    result: dict[str, dict[str, str]] = {}
    for root in ROOTS:
        if not root.exists():
            continue
        for path in root.rglob("*.cs"):
            s = path.as_posix()
            if any(marker in s for marker in SKIP_MARKERS):
                continue
            try:
                text = path.read_text(encoding="utf-8")
            except (OSError, UnicodeDecodeError):
                continue
            file_entries: dict[str, str] = {}
            for line in text.splitlines():
                m = DECL_RE.match(line)
                if not m:
                    continue
                ctype = m.group("type")
                for declarator in split_declarators(m.group("rest")):
                    dm = re.match(r"\s*([A-Za-z_]\w*)\s*=", declarator)
                    if dm:
                        file_entries[dm.group(1)] = ctype
            if file_entries:
                rel = path.relative_to(REPO).as_posix()
                result[rel] = file_entries
    return result


def load_ledger() -> dict:
    if not LEDGER.exists():
        fail(f"缺少台账文件 {LEDGER.relative_to(REPO)}；先运行 --write 生成后人工归类")
    try:
        data = json.loads(LEDGER.read_text(encoding="utf-8"))
    except json.JSONDecodeError as ex:
        fail(f"台账 JSON 解析失败: {ex}")
    if data.get("schema_version") != 1:
        fail("台账 schema_version 必须为 1")
    entries = data.get("entries")
    if not isinstance(entries, dict):
        fail("台账缺少 entries 映射")
    return data


def write_ledger() -> None:
    scanned = scan_consts()
    old_entries: dict[str, dict[str, list[str]]] = {}
    if LEDGER.exists():
        try:
            old = json.loads(LEDGER.read_text(encoding="utf-8"))
            old_entries = old.get("entries", {}) if isinstance(old, dict) else {}
        except json.JSONDecodeError:
            old_entries = {}

    new_entries: dict[str, dict[str, list[str]]] = {}
    kept = added = retyped = 0
    for file in sorted(scanned):
        for name, ctype in sorted(scanned[file].items()):
            prev = old_entries.get(file, {}).get(name)
            if isinstance(prev, list) and len(prev) == 3 and prev[0] == ctype and prev[1] in CATEGORIES:
                new_entries.setdefault(file, {})[name] = prev
                kept += 1
            elif isinstance(prev, list) and len(prev) == 3 and prev[0] != ctype:
                new_entries.setdefault(file, {})[name] = [ctype, "unclassified", "类型变更，请复核归类"]
                retyped += 1
            else:
                new_entries.setdefault(file, {})[name] = [ctype, "unclassified", "新增常量：迁入 feature_flags 分域目录 parameters，或在此登记分类与原因"]
                added += 1

    stale = 0
    for file, items in old_entries.items():
        for name in items:
            if name not in scanned.get(file, {}):
                stale += 1

    payload = {
        "schema_version": 1,
        "categories": CATEGORIES,
        "entries": new_entries,
    }
    LEDGER.write_text(json.dumps(payload, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"[WRITE] 台账刷新：保留 {kept} / 新增(待归类) {added} / 类型变更(待归类) {retyped} / 清理过期 {stale}")
    if added or retyped:
        print("[WARN] 未分类条目需人工编辑 const-classification-ledger.json 后才能通过门禁")


def fail(message: str) -> None:
    print(f"[FAIL] {message}")
    sys.exit(1)


def main() -> None:
    if "--write" in sys.argv:
        write_ledger()
        return

    ledger = load_ledger()
    entries: dict[str, dict[str, list[str]]] = ledger["entries"]
    scanned = scan_consts()

    errors: list[str] = []
    counts: dict[str, int] = {}

    for file, items in scanned.items():
        for name, ctype in sorted(items.items()):
            entry = entries.get(file, {}).get(name)
            if entry is None:
                errors.append(f"新增未登记常量 {file}::{name} ({ctype}) — 迁入 feature_flags 分域目录 parameters 或在台账登记归类")
                continue
            if not isinstance(entry, list) or len(entry) != 3:
                errors.append(f"台账条目格式非法 {file}::{name}（应为 [type, category, reason]）")
                continue
            etype, category, _reason = entry
            if etype != ctype:
                errors.append(f"类型漂移 {file}::{name}：台账 {etype}，源码 {ctype}")
                continue
            if category not in CATEGORIES:
                errors.append(f"未知分类 {file}::{name}: '{category}'")
                continue
            if category == "unclassified":
                errors.append(f"未分类常量 {file}::{name} ({ctype}) — 请登记归类原因")
                continue
            counts[category] = counts.get(category, 0) + 1

    for file in sorted(entries):
        for name in sorted(entries[file]):
            if name not in scanned.get(file, {}):
                errors.append(f"台账过期条目 {file}::{name} — 已迁移/删除，运行 --write 清理")

    if errors:
        total = len(errors)
        print(f"[FAIL] 数值常量分类台账发现 {total} 处问题：")
        for line in errors[:25]:
            print(f"  - {line}")
        if total > 25:
            print(f"  ... 其余 {total - 25} 条省略")
        sys.exit(1)

    total = sum(len(v) for v in entries.values())
    detail = " / ".join(f"{k}={counts.get(k, 0)}" for k in ("compiletime", "local", "unreachable", "internal"))
    if "--json" in sys.argv:
        print(json.dumps({"ok": True, "total": total, "byCategory": counts}, ensure_ascii=False))
    else:
        print(f"[OK] 数值常量分类台账通过：{total} 项在册（{detail}）")


if __name__ == "__main__":
    main()
