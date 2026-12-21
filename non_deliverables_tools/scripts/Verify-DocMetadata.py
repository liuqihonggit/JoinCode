#!/usr/bin/env python3
"""文书三要素与时效门禁 — 根因/触发条件/有效期登记对账（JCC-A 条例第三十七、四十一条）。

校验：
  registry    — doc_metadata.yaml 结构合法；登记文书路径存在、kind/日期合法、无重复。
  metadata    — 每个登记文书文首含「根因：/触发条件：/有效期：」三项且非空；
                有效期文本与登记册一致（内容唯一真相在文书，登记册只索引日期）。
  expiry      — 有效期已过且未续期即报「待确认」，拦截陈旧条文继续被当作依据。
  coverage    — scope 内新增规范文书必须登记；存量走 baseline 只减不增，
                基线僵尸（已不存在）提示收紧。

用法:
    python non_deliverables_tools/scripts/Verify-DocMetadata.py
    python non_deliverables_tools/scripts/Verify-DocMetadata.py --check-expiry
    python non_deliverables_tools/scripts/Verify-DocMetadata.py --write-baseline
"""
from __future__ import annotations

import argparse
import datetime as dt
import re
import sys
from pathlib import Path

try:
    import yaml
except ImportError:  # pragma: no cover - CI 已装 PyYAML
    print("[FAIL] 缺少 PyYAML：请先执行 python -m pip install pyyaml", file=sys.stderr)
    raise SystemExit(2)

ROOT = Path(__file__).resolve().parents[2]
REGISTRY = ROOT / "resources/jcca/doc_metadata.yaml"
SCAN_LINES = 40
VALID_KINDS = {"条例", "ADR", "design"}
DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")


def rel(path: Path) -> str:
    return path.relative_to(ROOT).as_posix()


def read_yaml(path: Path) -> dict:
    if not path.is_file():
        raise FileNotFoundError(f"缺少资源文件: {rel(path)}")
    data = yaml.safe_load(path.read_text(encoding="utf-8"))
    if not isinstance(data, dict):
        raise ValueError(f"资源文件不是 YAML 映射: {rel(path)}")
    return data


class Reporter:
    def __init__(self) -> None:
        self.failures: list[str] = []

    def ok(self, name: str, detail: str) -> None:
        print(f"[OK] {name}: {detail}")

    def fail(self, name: str, lines: list[str]) -> None:
        self.failures.extend(f"{name}: {line}" for line in lines)
        print(f"[FAIL] {name}: {len(lines)} 项")
        for line in lines[:30]:
            print(f"  - {line}")
        if len(lines) > 30:
            print(f"  ... 另有 {len(lines) - 30} 项")


def load_registry() -> tuple[dict, list[dict]]:
    data = read_yaml(REGISTRY)
    docs = data.get("documents", [])
    if not isinstance(docs, list):
        raise ValueError("documents 必须是列表")
    return data, docs


def check_registry(rep: Reporter, data: dict, docs: list[dict]) -> None:
    name = "文书登记结构"
    problems: list[str] = []
    markers = data.get("markers", {})
    for key in ("root_cause", "trigger", "expiry"):
        if not str(markers.get(key, "")).strip():
            problems.append(f"markers.{key} 缺失或为空")
    scope = data.get("scope", {})
    roots = scope.get("roots", [])
    if not isinstance(roots, list) or not roots:
        problems.append("scope.roots 缺失或为空")
    else:
        for r in roots:
            if not (ROOT / str(r)).is_dir():
                problems.append(f"scope.roots 指向不存在的目录: {r}")
    seen: set[str] = set()
    for item in docs:
        p = str(item.get("path", ""))
        if not p or not (ROOT / p).is_file():
            problems.append(f"登记文书不存在: {p!r}")
        if p in seen:
            problems.append(f"登记文书重复: {p}")
        seen.add(p)
        if item.get("kind") not in VALID_KINDS:
            problems.append(f"{p} kind 非法: {item.get('kind')!r}")
        vu = str(item.get("valid_until", ""))
        if not DATE_RE.match(vu):
            problems.append(f"{p} valid_until 格式非法（须 YYYY-MM-DD）: {vu!r}")
        else:
            try:
                dt.date.fromisoformat(vu)
            except ValueError:
                problems.append(f"{p} valid_until 不是有效日期: {vu!r}")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"{len(docs)} 份文书登记合法，三要素标记与扫描范围齐备")


def extract_fields(text: str, markers: dict) -> dict[str, str]:
    head = "\n".join(text.splitlines()[:SCAN_LINES])
    found: dict[str, str] = {}
    for key in ("root_cause", "trigger", "expiry"):
        token = str(markers.get(key, ""))
        match = re.search(re.escape(token) + r"\s*(.+)", head)
        found[key] = match.group(1).strip() if match else ""
    return found


def check_metadata(rep: Reporter, data: dict, docs: list[dict]) -> None:
    name = "文书三要素"
    problems: list[str] = []
    markers = data.get("markers", {})
    for item in docs:
        p = str(item.get("path", ""))
        path = ROOT / p
        if not path.is_file():
            continue
        fields = extract_fields(path.read_text(encoding="utf-8", errors="replace"), markers)
        for key, label in (("root_cause", "根因"), ("trigger", "触发条件"), ("expiry", "有效期")):
            if not fields[key]:
                problems.append(f"{p} 缺 {label}（前 {SCAN_LINES} 行内须含「{markers.get(key)}内容」）")
        want_date = str(item.get("valid_until", ""))
        doc_date = fields["expiry"]
        if doc_date and want_date and want_date not in doc_date:
            problems.append(f"{p} 有效期文本与登记册不一致: 文书={doc_date!r} 登记={want_date!r}")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"{len(docs)} 份登记文书均含根因/触发条件/有效期，日期一致")


def check_expiry(rep: Reporter, docs: list[dict]) -> None:
    name = "文书时效（待确认）"
    today = dt.date.today()
    stale: list[str] = []
    for item in docs:
        vu = str(item.get("valid_until", ""))
        if not DATE_RE.match(vu):
            continue
        try:
            due = dt.date.fromisoformat(vu)
        except ValueError:
            continue
        if due < today:
            stale.append(f"{item.get('path')} 有效期 {vu} 已过（距今天 {(today - due).days} 天），须复审续期")
    if stale:
        rep.fail(name, stale)
    else:
        rep.ok(name, f"{len(docs)} 份登记文书均在有效期内（今日 {today.isoformat()}）")


def collect_scope_files(data: dict) -> set[str]:
    found: set[str] = set()
    for root_rel in data.get("scope", {}).get("roots", []):
        base = ROOT / str(root_rel)
        if not base.is_dir():
            continue
        for path in base.rglob("*.md"):
            found.add(rel(path))
    return found


def read_baseline(data: dict) -> set[str]:
    path = ROOT / str(data.get("baseline", ""))
    if not path.is_file():
        return set()
    return {
        line.strip()
        for line in path.read_text(encoding="utf-8").splitlines()
        if line.strip() and not line.startswith("#")
    }


def write_baseline(data: dict) -> None:
    path = ROOT / str(data.get("baseline", ""))
    path.parent.mkdir(parents=True, exist_ok=True)
    files = sorted(collect_scope_files(data))
    stated = {str(i.get("path", "")) for i in data.get("documents", [])}
    entries = [p for p in files if p not in stated]
    header = [
        "# JCC-A 条例第三十七条：存量规范文书基线（只减不增）",
        "# 格式: 仓库相对路径；新增规范文书必须登记进 resources/jcca/doc_metadata.yaml",
        "# 更新: python non_deliverables_tools/scripts/Verify-DocMetadata.py --write-baseline",
        "",
    ]
    path.write_bytes(("\n".join(header + entries) + "\n").encode("utf-8"))
    print(f"已写入文书基线: {rel(path)}（{len(entries)} 条存量，{len(stated)} 条已登记不计入）")


def check_coverage(rep: Reporter, data: dict, docs: list[dict]) -> None:
    name = "新文书登记覆盖"
    files = collect_scope_files(data)
    stated = {str(i.get("path", "")) for i in docs}
    baseline = read_baseline(data)
    unregistered = sorted(files - stated - baseline)
    zombies = sorted(baseline - files)
    problems = [f"新增规范文书未登记三要素: {p}" for p in unregistered]
    problems += [f"基线僵尸（文件已不存在，请 --write-baseline 收紧）: {p}" for p in zombies]
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"scope 内 {len(files)} 份文书：登记 {len(stated)}，存量基线 {len(baseline)}，无新增漏登")


def main() -> int:
    parser = argparse.ArgumentParser(description="文书三要素与时效门禁")
    parser.add_argument("--check-registry", action="store_true", help="只校验登记册结构")
    parser.add_argument("--check-metadata", action="store_true", help="只校验文书三要素内容")
    parser.add_argument("--check-expiry", action="store_true", help="只校验有效期")
    parser.add_argument("--check-coverage", action="store_true", help="只校验新增文书登记覆盖")
    parser.add_argument("--write-baseline", action="store_true", help="按当前 scope 重写存量基线")
    args = parser.parse_args()

    try:
        data, docs = load_registry()
    except (FileNotFoundError, ValueError) as exc:
        print(f"[FAIL] 载入门禁登记失败: {exc}", file=sys.stderr)
        return 1

    if args.write_baseline:
        write_baseline(data)
        return 0

    selected = {
        "registry": args.check_registry,
        "metadata": args.check_metadata,
        "expiry": args.check_expiry,
        "coverage": args.check_coverage,
    }
    run_all = not any(selected.values())
    rep = Reporter()
    if run_all or selected["registry"]:
        check_registry(rep, data, docs)
    if run_all or selected["metadata"]:
        check_metadata(rep, data, docs)
    if run_all or selected["expiry"]:
        check_expiry(rep, docs)
    if run_all or selected["coverage"]:
        check_coverage(rep, data, docs)

    if rep.failures:
        print(f"文书三要素门禁失败：{len(rep.failures)} 项", file=sys.stderr)
        return 1
    print("文书三要素门禁通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())
