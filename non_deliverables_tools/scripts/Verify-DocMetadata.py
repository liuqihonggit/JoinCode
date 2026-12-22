#!/usr/bin/env python3
"""文书三要素与时效门禁 — 根因/触发条件/有效期登记对账（JCC-A 条例第三十七、三十三、四十一条）。

校验：
  registry    — doc_metadata.yaml 结构合法；登记文书路径存在、kind/日期合法、无重复。
  metadata    — 每个登记文书文首含「根因：/触发条件：/有效期：」三项且非空；
                有效期文本与登记册一致（内容唯一真相在文书，登记册只索引日期）；
                登记的 design 文书必须含实验（假设/变量/指标）或多候选（候选/对比取舍）要素。
  expiry      — 有效期已过且未续期即报「待确认」，拦截陈旧条文继续被当作依据。
  coverage    — scope 内新增规范文书必须登记；存量走 baseline 只减不增（baseline_limit 为硬上限，
                基线僵尸提示收紧）；--write-baseline 只能缩减基线，不得抬高上限。
  index       — docs/README.md 的四状态计数与 ADR 目录地图和实际文件数对账，防止陈旧计数误导。
  style       — 登记文书只写现行规则，不得回灌用户指令、增补历史、修订史章节或落地台账链接等过程留痕。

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
README = ROOT / "docs/README.md"
SCAN_LINES = 40
VALID_KINDS = {"条例", "ADR", "design"}
DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")
# design 文书语义（条例第三十三条）：AB/AAB/消融实验设计或多候选方案设计
DESIGN_EXPERIMENT_RE = re.compile(r"假设[\s\S]{0,4000}?变量[\s\S]{0,4000}?指标|实验组|对照组|消融实验")
DESIGN_CANDIDATE_RE = re.compile(r"候选[\s\S]{0,4000}?(对比|取舍)")
STATUS_ROW_RE = re.compile(r"\[\`(implemented|archived|proposed)/\`\]\([^)]*\)\s*\|[^|（]*（([^）]*)）")
ADR_MAP_HEADER_RE = re.compile(r"## ADR 目录地图（implemented/adr，(\d+) 个主题，(\d+) 个）")
ADR_MAP_ROW_RE = re.compile(r"\|\s*\[\`([^`]+)/\`\]\(implemented/adr/\1/\)\s*\|\s*(\d+)\s*\|")
TRACE_RULES = (
    (re.compile(r"用户指令"), "用户指令留痕"),
    (re.compile(r"增补第[一二三四五六七八九十\d]+[章条]"), "增补历史"),
    (re.compile(r"(?m)^#+\s*(?:修订史|修订记录|变更记录|版本历史|Changelog)\s*$"), "修订历史章节"),
    (re.compile(r"落地与验收见\s*\["), "落地/验收过程链接"),
    (re.compile(r"状态：[^\n]*增补"), "状态行增补历史"),
)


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
        if item.get("kind") == "design":
            body = path.read_text(encoding="utf-8", errors="replace")
            if not (DESIGN_EXPERIMENT_RE.search(body) or DESIGN_CANDIDATE_RE.search(body)):
                problems.append(f"{p} 为 design 但缺少实验（假设/变量/指标）或多候选（候选/对比取舍）要素（条例第三十三条）")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"{len(docs)} 份登记文书均含根因/触发条件/有效期，日期一致，design 语义合规")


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


def write_baseline(data: dict) -> int:
    path = ROOT / str(data.get("baseline", ""))
    files = sorted(collect_scope_files(data))
    stated = {str(i.get("path", "")) for i in data.get("documents", [])}
    entries = [p for p in files if p not in stated]
    limit = int(data.get("baseline_limit", 0))
    if len(entries) > limit:
        print(f"[FAIL] 拒绝写入基线：当前未登记文书 {len(entries)} 条 > baseline_limit {limit}；"
              f"新增规范文书必须登记进 doc_metadata.yaml，不得靠扩充基线绕过", file=sys.stderr)
        return 1
    path.parent.mkdir(parents=True, exist_ok=True)
    header = [
        "# JCC-A 条例第三十七条：存量规范文书基线（只减不增）",
        "# 格式: 仓库相对路径；新增规范文书必须登记进 resources/jcca/doc_metadata.yaml",
        "# 更新: python non_deliverables_tools/scripts/Verify-DocMetadata.py --write-baseline",
        "",
    ]
    path.write_bytes(("\n".join(header + entries) + "\n").encode("utf-8"))
    if len(entries) < limit:
        text = REGISTRY.read_text(encoding="utf-8")
        text = re.sub(r"(?m)^baseline_limit:\s*\d+\s*$", f"baseline_limit: {len(entries)}", text)
        REGISTRY.write_bytes(text.encode("utf-8"))
        print(f"baseline_limit 已随基线收紧: {limit} → {len(entries)}")
    print(f"已写入文书基线: {rel(path)}（{len(entries)} 条存量，{len(stated)} 条已登记不计入）")
    return 0


def check_coverage(rep: Reporter, data: dict, docs: list[dict]) -> None:
    name = "新文书登记覆盖"
    files = collect_scope_files(data)
    stated = {str(i.get("path", "")) for i in docs}
    baseline = read_baseline(data)
    limit = int(data.get("baseline_limit", 0))
    unregistered = sorted(files - stated - baseline)
    zombies = sorted(baseline - files)
    problems = [f"新增规范文书未登记三要素: {p}" for p in unregistered]
    problems += [f"基线僵尸（文件已不存在，请 --write-baseline 收紧）: {p}" for p in zombies]
    if len(baseline) > limit:
        problems.append(f"存量基线 {len(baseline)} 条超过 baseline_limit {limit}（只减不增，禁止靠扩基线绕过登记）")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"scope 内 {len(files)} 份文书：登记 {len(stated)}，存量基线 {len(baseline)}/{limit}，无新增漏登")


def check_index(rep: Reporter) -> None:
    name = "索引计数"
    problems: list[str] = []
    if not README.is_file():
        rep.fail(name, ["缺少 docs/README.md"])
        return
    text = README.read_text(encoding="utf-8", errors="replace")
    seen_states: set[str] = set()
    for match in STATUS_ROW_RE.finditer(text):
        state, pairs_text = match.group(1), match.group(2)
        seen_states.add(state)
        listed = {k: int(v) for k, v in re.findall(r"(\w+)\s+(\d+)", pairs_text)}
        base = ROOT / "docs" / state
        actual_dirs = {d.name: len(list(d.rglob("*.md"))) for d in base.iterdir() if d.is_dir()} if base.is_dir() else {}
        for kind, count in sorted(listed.items()):
            actual = actual_dirs.get(kind, 0)
            if actual != count:
                problems.append(f"docs/README.md {state}/{kind} 计数={count}，实际={actual}")
        for kind in sorted(set(actual_dirs) - set(listed)):
            problems.append(f"docs/README.md {state} 表缺少类型 {kind}（实际 {actual_dirs[kind]} 份）")
    for state in ("implemented", "archived", "proposed"):
        if state not in seen_states:
            problems.append(f"docs/README.md 未找到 {state} 状态计数行")
    m = ADR_MAP_HEADER_RE.search(text)
    adr_base = ROOT / "docs/implemented/adr"
    actual_dirs = {d.name: len(list(d.rglob("*.md"))) for d in adr_base.iterdir() if d.is_dir()} if adr_base.is_dir() else {}
    actual_total = sum(actual_dirs.values())
    if not m:
        problems.append("docs/README.md 未找到 ADR 目录地图标题")
    else:
        theme_count, total_count = int(m.group(1)), int(m.group(2))
        if theme_count != len(actual_dirs):
            problems.append(f"ADR 目录地图主题数={theme_count}，实际={len(actual_dirs)}")
        if total_count != actual_total:
            problems.append(f"ADR 目录地图总数={total_count}，实际={actual_total}")
        listed_dirs: dict[str, int] = {}
        for row in ADR_MAP_ROW_RE.finditer(text):
            listed_dirs[row.group(1)] = int(row.group(2))
        for d, count in sorted(listed_dirs.items()):
            if actual_dirs.get(d, 0) != count:
                problems.append(f"ADR 目录地图 {d}/ 计数={count}，实际={actual_dirs.get(d, 0)}")
        for d in sorted(set(actual_dirs) - set(listed_dirs)):
            problems.append(f"ADR 目录地图缺少目录 {d}/（实际 {actual_dirs[d]} 份）")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"docs/README.md 四状态计数与 ADR 目录地图（{actual_total} 个 ADR）全部对账通过")


def check_style(rep: Reporter, docs: list[dict]) -> None:
    name = "文书体例（减少留痕）"
    problems: list[str] = []
    for item in docs:
        p = str(item.get("path", ""))
        path = ROOT / p
        if not path.is_file():
            continue
        body = path.read_text(encoding="utf-8", errors="replace")
        for pattern, label in TRACE_RULES:
            if pattern.search(body):
                problems.append(f"{p} 含过程留痕：{label}")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"{len(docs)} 份登记文书只写现行规则，无用户指令/增补历史/修订史/验收台账留痕")


def main() -> int:
    parser = argparse.ArgumentParser(description="文书三要素与时效门禁")
    parser.add_argument("--check-registry", action="store_true", help="只校验登记册结构")
    parser.add_argument("--check-metadata", action="store_true", help="只校验文书三要素内容")
    parser.add_argument("--check-expiry", action="store_true", help="只校验有效期")
    parser.add_argument("--check-coverage", action="store_true", help="只校验新增文书登记覆盖")
    parser.add_argument("--check-index", action="store_true", help="只校验 docs/README.md 计数与目录地图")
    parser.add_argument("--check-style", action="store_true", help="只校验登记文书不含过程留痕")
    parser.add_argument("--write-baseline", action="store_true", help="按当前 scope 重写存量基线（只减不增）")
    args = parser.parse_args()

    try:
        data, docs = load_registry()
    except (FileNotFoundError, ValueError) as exc:
        print(f"[FAIL] 载入门禁登记失败: {exc}", file=sys.stderr)
        return 1

    if args.write_baseline:
        return write_baseline(data)

    selected = {
        "registry": args.check_registry,
        "metadata": args.check_metadata,
        "expiry": args.check_expiry,
        "coverage": args.check_coverage,
        "index": args.check_index,
        "style": args.check_style,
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
    if run_all or selected["index"]:
        check_index(rep)
    if run_all or selected["style"]:
        check_style(rep, docs)

    if rep.failures:
        print(f"文书三要素门禁失败：{len(rep.failures)} 项", file=sys.stderr)
        return 1
    print("文书三要素门禁通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())
