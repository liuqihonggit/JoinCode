#!/usr/bin/env python3
"""全仓类字段/自动属性盘点 — 输出「字段大户」报告，供评估字段过多规则的阈值。

用法:
  python -u Verify-ClassFieldCount.py [--top 30] [--min-members 10] [--output path]

口径:
  - 仅统计 class/record/struct 块内第一层的「实例字段」与「自动属性」
  - 排除 const / static 字段（常量类不算职责过载）与 record 位置参数
  - 测试/配置类单独标注 Test/ConfigLike，供阈值白名单参考
  - 排除 artifacts/obj/bin/.git/.xxx/.nuget/.codeartsdoer/node_modules 与生成代码
  - 启发式扫描（括号匹配 + 行模式），用于盘点排序，不追求编译器级精确
"""
from __future__ import annotations

import argparse
import os
import re
from pathlib import Path

EXCLUDE_DIRS = {
    "artifacts", "obj", "bin", ".git", ".xxx", ".nuget", ".codeartsdoer",
    "node_modules", "testresults", ".vs",
}
EXCLUDE_FILE_SUFFIXES = (".g.cs", ".designer.cs", "assemblyinfo.cs")

TYPE_RE = re.compile(r"\b(?:class|record|struct)\s+([A-Za-z_]\w*)")
FIELD_RE = re.compile(
    r"^\s*(?:(?:public|private|protected|internal|static|readonly|volatile|const|required|new|unsafe|fixed)\s+)*"
    r"[\w<>\[\],\.\?]+\s+[A-Za-z_]\w*\s*(?:=.*)?;\s*$"
)
AUTO_PROP_RE = re.compile(
    r"^\s*(?:(?:public|private|protected|internal|static|required|new|virtual|override|sealed|abstract)\s+)*"
    r"[\w<>\[\],\.\?]+\s+[A-Za-z_]\w*\s*\{\s*(?:get|set|init)\s*;\s*(?:(?:get|set|init)\s*;\s*)?\}\s*$"
)
SKIP_LINE_PREFIXES = ("//", "///", "[", "#", "*", "/*")


def iter_cs_files(root: Path):
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d.lower() not in EXCLUDE_DIRS]
        for name in filenames:
            if not name.endswith(".cs"):
                continue
            low = name.lower()
            if any(low.endswith(suffix) for suffix in EXCLUDE_FILE_SUFFIXES):
                continue
            yield Path(dirpath) / name


def find_type_blocks(text: str):
    """返回 (类型名, 类型关键字, 块内文本, 起始行号) — 按大括号平衡提取；跳过无 body 的 record。"""
    for match in TYPE_RE.finditer(text):
        keyword = match.group(0).split()[0]
        brace = text.find("{", match.end())
        if brace < 0:
            continue
        if ";" in text[match.end():brace]:
            continue
        depth = 0
        end = -1
        for index in range(brace, len(text)):
            ch = text[index]
            if ch == "{":
                depth += 1
            elif ch == "}":
                depth -= 1
                if depth == 0:
                    end = index
                    break
        if end > 0:
            line_no = text.count("\n", 0, match.start()) + 1
            yield match.group(1), keyword, text[brace + 1:end], line_no


def count_members(block: str) -> tuple[int, int]:
    """统计块内第一层「实例字段」与「自动属性」；忽略方法体、const/static 字段。"""
    fields = 0
    properties = 0
    depth = 0
    for raw_line in block.splitlines():
        stripped = raw_line.strip()
        if not stripped:
            continue
        if depth == 0 and not stripped.startswith(SKIP_LINE_PREFIXES):
            is_static_or_const = " const " in f" {stripped} " or " static " in f" {stripped} "
            if AUTO_PROP_RE.match(raw_line):
                if not is_static_or_const:
                    properties += 1
            elif not is_static_or_const and "=>" not in stripped and FIELD_RE.match(raw_line):
                fields += 1
        depth += raw_line.count("{") - raw_line.count("}")
        if depth < 0:
            depth = 0
    return fields, properties


def classify(path: Path, type_name: str, keyword: str) -> str:
    lowered_path = str(path).replace("\\", "/").lower()
    tags = []
    if keyword == "record":
        tags.append("Record")
    elif keyword == "struct":
        tags.append("Struct")
    if "_tests/" in lowered_path or "/tests/" in lowered_path or "/test/" in lowered_path or "tests." in lowered_path:
        tags.append("Test")
    if any(token in type_name.lower() for token in ("dto", "options", "settings", "config", "state", "result", "request", "response")):
        tags.append("ConfigLike")
    return ",".join(tags) or "-"


def main() -> int:
    parser = argparse.ArgumentParser(description="类字段/自动属性盘点")
    parser.add_argument("--root", default=str(Path(__file__).resolve().parents[3]))
    parser.add_argument("--top", type=int, default=30)
    parser.add_argument("--min-members", type=int, default=10)
    parser.add_argument("--output", default="")
    args = parser.parse_args()

    root = Path(args.root).resolve()
    rows = []
    scanned_files = 0
    type_count = 0

    for path in iter_cs_files(root):
        scanned_files += 1
        try:
            text = path.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        for type_name, keyword, block, line_no in find_type_blocks(text):
            type_count += 1
            fields, properties = count_members(block)
            total = fields + properties
            if total < args.min_members:
                continue
            rows.append({
                "type": type_name,
                "keyword": keyword,
                "file": str(path.relative_to(root)).replace("\\", "/"),
                "line": line_no,
                "fields": fields,
                "properties": properties,
                "total": total,
                "tag": classify(path, type_name, keyword),
            })

    rows.sort(key=lambda row: (-row["total"], row["file"]))
    top_rows = rows[:args.top]

    output_path = Path(args.output) if args.output else root / ".xxx" / "logs" / "class-field-count-report.md"
    output_path.parent.mkdir(parents=True, exist_ok=True)
    lines = [
        "# 全仓类字段/自动属性盘点报告",
        "",
        f"- 扫描文件: {scanned_files}",
        f"- 类型总数: {type_count}",
        f"- 达到阈值(>={args.min_members})的类型: {len(rows)}",
        "",
        "| # | 类型 | 文件:行 | 实例字段 | 自动属性 | 合计 | 标记 |",
        "|---|---|---|---|---|---|---|",
    ]
    for index, row in enumerate(top_rows, 1):
        lines.append(
            f"| {index} | {row['type']} | {row['file']}:{row['line']} | "
            f"{row['fields']} | {row['properties']} | {row['total']} | {row['tag']} |"
        )
    lines.append("")
    lines.append("> 口径：启发式统计（类块第一层的实例字段 + 自动属性），排除 const/static 字段与 record 位置参数；多行属性可能漏计。")
    output_path.write_text("\n".join(lines), encoding="utf-8")

    print(f"扫描文件={scanned_files} 类型={type_count} 达标(>={args.min_members})={len(rows)}")
    print(f"报告: {output_path}")
    print("")
    print(f"{'类型':<42} {'字段':>4} {'属性':>4} {'合计':>4}  文件")
    for row in top_rows:
        print(f"{row['type']:<42} {row['fields']:>4} {row['properties']:>4} {row['total']:>4}  {row['file']}:{row['line']}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())