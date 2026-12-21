#!/usr/bin/env python3
"""JCC-A 条例门禁 — 条文对账 + 落层洋葱 + 生产零锁 + 状态机登记（ADR 0241）。

JCC-A 条例（docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md）
的执法入口。逐项校验：

  registry           — 条例正文的章/条与 resources/jcca/regulation.yaml 双向一致；
                        硬性条文必须有可执行执法者（analyzer/script/check），
                        评审条文必须有 review/adr 依据；执法者真实存在。
  layer-model        — 读 resources/jcca/layers.yaml：modules/** 生产 csproj 必须
                        归入且仅归入一层；不得在项目目录之外散落 .cs 文件。
  onion-dependencies — 低层不得引用高层；违规清单与
                        non_deliverables_tools/jcca/onion-baseline.txt 对账（只减不增）。
  locks              — 复用 Verify-NoLockPrimitives 扫描口径：生产代码
                        （modules/** 非测试项目）显式锁原语必须为零。
  state-machines     — resources/jcca/state_machines.yaml 登记的类型、文件与
                        [FsmStateMachine]/StateMachine<T>/ActorFsm 机制真实存在。

用法:
    python non_deliverables_tools/scripts/Verify-JccaRegulation.py
    python non_deliverables_tools/scripts/Verify-JccaRegulation.py --check-registry
    python non_deliverables_tools/scripts/Verify-JccaRegulation.py --check-layer-model
    python non_deliverables_tools/scripts/Verify-JccaRegulation.py --write-onion-baseline
"""

from __future__ import annotations

import argparse
import importlib.util
import os
import re
import sys
from pathlib import Path
from xml.etree import ElementTree as ET

try:
    import yaml
except ImportError:  # pragma: no cover - CI 已装 PyYAML；缺失时给出明确操作提示
    print("[FAIL] 缺少 PyYAML：请先执行 python -m pip install pyyaml", file=sys.stderr)
    raise SystemExit(2)

ROOT = Path(__file__).resolve().parents[2]
REGISTRY = ROOT / "resources/jcca/regulation.yaml"
LAYERS = ROOT / "resources/jcca/layers.yaml"
STATE_MACHINES = ROOT / "resources/jcca/state_machines.yaml"
KNOWN_CHECKS = {"registry", "layer-model", "onion-dependencies", "lock-production-zero", "state-machines"}
VALID_KINDS = {"总则", "附则", "硬性", "评审"}
HARD_ENFORCERS = ("analyzer:", "script:", "check:")
REVIEW_ENFORCERS = ("review:", "adr:")

CN_DIGITS = {"零": 0, "〇": 0, "一": 1, "二": 2, "两": 2, "三": 3, "四": 4,
             "五": 5, "六": 6, "七": 7, "八": 8, "九": 9}
CN_UNITS = {"十": 10, "百": 100}
CHAPTER_RE = re.compile(r"^##\s+第([一二三四五六七八九十百零〇两]+)章\s+(.+?)\s*$", re.M)
ARTICLE_RE = re.compile(r"^###\s+第([一二三四五六七八九十百零〇两]+)条【([^】]+)】\s*$", re.M)


def cn_to_int(text: str) -> int:
    total = 0
    current = 0
    for ch in text:
        if ch in CN_DIGITS:
            current = CN_DIGITS[ch]
        elif ch in CN_UNITS:
            unit = CN_UNITS[ch]
            total += (current or 1) * unit
            current = 0
        else:
            raise ValueError(f"无法识别的中文数字: {text}")
    return total + current


def read_yaml(path: Path) -> dict:
    if not path.is_file():
        raise FileNotFoundError(f"缺少资源文件: {path.relative_to(ROOT).as_posix()}")
    data = yaml.safe_load(path.read_text(encoding="utf-8"))
    if not isinstance(data, dict):
        raise ValueError(f"资源文件不是 YAML 映射: {path.relative_to(ROOT).as_posix()}")
    return data


def rel(path: Path) -> str:
    return path.relative_to(ROOT).as_posix()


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


# --------------------------------------------------------------------------- registry

def parse_adr_articles(adr_path: Path) -> tuple[list[tuple[int, str]], list[tuple[int, int, str]]]:
    text = adr_path.read_text(encoding="utf-8")
    chapters: list[tuple[int, str, int]] = []
    for m in CHAPTER_RE.finditer(text):
        chapters.append((cn_to_int(m.group(1)), m.group(2).strip(), m.start()))
    articles: list[tuple[int, int, str]] = []
    for m in ARTICLE_RE.finditer(text):
        chapter_id = 0
        for cid, _title, pos in chapters:
            if pos < m.start():
                chapter_id = cid
        articles.append((cn_to_int(m.group(1)), chapter_id, m.group(2).strip()))
    return [(c[0], c[1]) for c in chapters], articles


def discover_analyzer_ids() -> dict[str, Path]:
    found: dict[str, Path] = {}
    base = ROOT / "modules/generators"
    if not base.is_dir():
        return found
    pattern = re.compile(r'Id\s*=\s*"(JCC\d+)"')
    for path in base.rglob("*.cs"):
        if any(part in {"obj", "bin"} for part in path.parts):
            continue
        for m in pattern.finditer(path.read_text(encoding="utf-8", errors="replace")):
            found.setdefault(m.group(1), path)
    return found


def check_registry(rep: Reporter) -> None:
    name = "JCC-A 条文登记"
    problems: list[str] = []
    reg = read_yaml(REGISTRY)
    adr_rel = reg.get("regulation", {}).get("adr", "")
    adr_path = ROOT / adr_rel if adr_rel else None
    if adr_path is None or not adr_path.is_file():
        rep.fail(name, [f"regulation.yaml 的 regulation.adr 不存在: {adr_rel!r}"])
        return

    adr_chapters, adr_articles = parse_adr_articles(adr_path)
    yaml_chapters = [(int(c["id"]), str(c["title"])) for c in reg.get("chapters", [])]
    if adr_chapters != yaml_chapters:
        problems.append(f"章不一致: 条例={adr_chapters} 登记={yaml_chapters}")

    yaml_articles = reg.get("articles", [])
    adr_pairs = [(aid, title) for aid, _cid, title in adr_articles]
    yaml_pairs = [(int(a["id"]), str(a["title"])) for a in yaml_articles]
    if adr_pairs != yaml_pairs:
        missing = sorted(set(adr_pairs) - set(yaml_pairs))
        extra = sorted(set(yaml_pairs) - set(adr_pairs))
        if missing:
            problems.append(f"条例有条文未登记: {missing}")
        if extra:
            problems.append(f"登记有条文不在条例正文: {extra}")
        if not missing and not extra:
            problems.append("条文顺序不一致")

    for aid, cid, _title in adr_articles:
        entry = next((a for a in yaml_articles if int(a["id"]) == aid), None)
        if entry is not None and int(entry.get("chapter", 0)) != cid:
            problems.append(f"第{aid}条章属不符: 条例第{cid}章 登记第{entry.get('chapter')}章")

    analyzer_ids = discover_analyzer_ids()
    chapters_valid = {int(c["id"]) for c in reg.get("chapters", [])}
    seen_ids: set[int] = set()
    for entry in yaml_articles:
        aid = int(entry["id"])
        if aid in seen_ids:
            problems.append(f"第{aid}条重复登记")
        seen_ids.add(aid)
        if int(entry.get("chapter", 0)) not in chapters_valid:
            problems.append(f"第{aid}条章号非法: {entry.get('chapter')}")
        kind = entry.get("kind")
        if kind not in VALID_KINDS:
            problems.append(f"第{aid}条 kind 非法: {kind!r}")
            continue
        enforcers = entry.get("enforcers") or []
        if not isinstance(enforcers, list):
            problems.append(f"第{aid}条 enforcers 必须是列表")
            continue
        if kind == "硬性" and not any(str(e).startswith(HARD_ENFORCERS) for e in enforcers):
            problems.append(f"第{aid}条为硬性条文但无可执行执法者（analyzer/script/check）")
        if kind == "评审" and not any(str(e).startswith(REVIEW_ENFORCERS) for e in enforcers):
            problems.append(f"第{aid}条为评审条文但无 review/adr 依据")
        for raw in enforcers:
            value = str(raw)
            if value.startswith("analyzer:"):
                rule_id = value.split(":", 1)[1]
                if rule_id not in analyzer_ids:
                    problems.append(f"第{aid}条引用的分析器 {rule_id} 在 modules/generators 中不存在")
            elif value.startswith("script:"):
                target = ROOT / value.split(":", 1)[1]
                if not target.is_file():
                    problems.append(f"第{aid}条引用的门禁脚本不存在: {value.split(':', 1)[1]}")
            elif value.startswith("check:"):
                check = value.split(":", 1)[1]
                if check not in KNOWN_CHECKS:
                    problems.append(f"第{aid}条引用未知内置检查: {check}")
            elif value.startswith("adr:"):
                target = ROOT / value.split(":", 1)[1]
                if not target.is_file():
                    problems.append(f"第{aid}条引用的 ADR 不存在: {value.split(':', 1)[1]}")
            elif value.startswith("review:"):
                if not value.split(":", 1)[1].strip():
                    problems.append(f"第{aid}条 review 执法者缺少评审环节名称")
            else:
                problems.append(f"第{aid}条执法者格式非法: {value!r}")

    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"{len(adr_chapters)} 章 / {len(adr_articles)} 条，条文与登记双向一致，执法者全部存在")


# --------------------------------------------------------------------------- layer model

def load_layer_config() -> tuple[dict, dict[str, int], list[dict]]:
    data = read_yaml(LAYERS)
    orders: dict[str, int] = {}
    for layer in data.get("layers", []):
        orders[str(layer["id"])] = int(layer["order"])
    if not orders:
        raise ValueError("layers.yaml 缺少 layers 定义")
    rules = data.get("rules", [])
    for rule in rules:
        if "layer" not in rule or str(rule["layer"]) not in orders:
            raise ValueError(f"layers.yaml 规则引用了未定义层: {rule}")
    return data, orders, rules


def is_excluded_project(proj: Path, scope: dict) -> bool:
    parts = proj.relative_to(ROOT).parts
    excluded_segments = set(scope.get("exclude_dir_segments", ["obj", "bin"]))
    if any(part in excluded_segments for part in parts):
        return True
    dir_lower = proj.parent.name.lower()
    name_lower = proj.name.lower()
    for suffix in scope.get("exclude_dir_suffixes", []):
        if dir_lower.endswith(str(suffix).lower()):
            return True
    for needle in scope.get("exclude_dir_contains", []):
        if str(needle).lower() in dir_lower:
            return True
    for needle in scope.get("exclude_name_contains", []):
        if str(needle).lower() in name_lower:
            return True
    return False


def classify_project(proj: Path, rules: list[dict]) -> str | None:
    rel_parts = proj.relative_to(ROOT).as_posix().split("/")
    domain = rel_parts[1] if len(rel_parts) > 1 else ""
    dir_lower = proj.parent.name.lower()
    name_lower = proj.stem.lower()
    segments = dir_lower.split("_")
    for rule in rules:
        if rule.get("default"):
            return str(rule["layer"])
        conditions = []
        if "domain_in" in rule:
            conditions.append(domain.lower() in {str(x).lower() for x in rule["domain_in"]})
        if "dir_suffix_in" in rule:
            conditions.append(any(dir_lower.endswith(str(x).lower()) for x in rule["dir_suffix_in"]))
        if "dir_segment_in" in rule:
            conditions.append(any(seg in {str(x).lower() for x in rule["dir_segment_in"]} for seg in segments))
        if "name_suffix_in" in rule:
            conditions.append(any(name_lower.endswith(str(x).lower()) for x in rule["name_suffix_in"]))
        if "dir_contains_in" in rule:
            conditions.append(any(str(x).lower() in dir_lower for x in rule["dir_contains_in"]))
        if conditions and all(conditions):
            return str(rule["layer"])
    return None


def scan_projects() -> tuple[dict[str, dict], dict[str, int], list[str]]:
    data, orders, rules = load_layer_config()
    scope = data.get("scope", {})
    projects: dict[str, dict] = {}
    unclassified: list[str] = []
    overrides: dict[str, str] = {}
    for item in data.get("overrides", []) or []:
        proj_rel = str(item.get("project", "")).replace("\\", "/")
        layer = str(item.get("layer", ""))
        reason = str(item.get("reason", "")).strip()
        if not proj_rel or layer not in orders or not reason:
            unclassified.append(f"layers.yaml overrides 非法（需 project/layer/reason）: {item}")
            continue
        if not (ROOT / proj_rel).is_file():
            unclassified.append(f"layers.yaml overrides 指向不存在的项目: {proj_rel}")
            continue
        if proj_rel in overrides:
            unclassified.append(f"layers.yaml overrides 重复登记: {proj_rel}")
            continue
        overrides[proj_rel] = layer
    root = ROOT / str(scope.get("root", "modules"))
    for proj in sorted(root.rglob("*.csproj")):
        if is_excluded_project(proj, scope):
            continue
        proj_rel = rel(proj)
        layer = overrides.get(proj_rel) or classify_project(proj, rules)
        if layer is None:
            unclassified.append(proj_rel)
            continue
        projects[proj_rel] = {"path": proj, "layer": layer, "refs": []}
    # 解析 ProjectReference（剔除 Analyzer 引用）
    for item in projects.values():
        proj: Path = item["path"]
        try:
            tree = ET.parse(proj)
        except ET.ParseError as exc:
            unclassified.append(f"{rel(proj)} 解析失败: {exc}")
            continue
        refs: list[str] = []
        for el in tree.iter():
            if not el.tag.endswith("ProjectReference"):
                continue
            if el.attrib.get("OutputItemType") == "Analyzer":
                continue
            inc = el.attrib.get("Include", "")
            if not inc or not inc.lower().endswith(".csproj"):
                continue
            inc_clean = inc.replace("$(RepoRoot)", "").replace("\\", "/")
            target = (ROOT / inc_clean.lstrip("/")).resolve()
            try:
                target_rel = target.relative_to(ROOT.resolve()).as_posix()
            except ValueError:
                continue
            if target_rel in projects:
                refs.append(target_rel)
        item["refs"] = sorted(set(refs))
    return projects, orders, unclassified


def check_layer_model(rep: Reporter) -> None:
    name = "JCC-A 层模型"
    try:
        projects, _orders, unclassified = scan_projects()
    except (FileNotFoundError, ValueError) as exc:
        rep.fail(name, [str(exc)])
        return

    problems = [f"未归层项目: {item}" for item in unclassified]
    # 文件摆放：modules/** 的 .cs 必须落在某个 csproj 的祖先目录链里
    scope = read_yaml(LAYERS).get("scope", {})
    excluded_segments = set(scope.get("exclude_dir_segments", ["obj", "bin"]))
    modules_root = ROOT / str(scope.get("root", "modules"))
    # 也把被排除的测试项目目录当作合法摆放点（测试 .cs 同样要放在项目目录内）
    all_proj_dirs = {item["path"].parent.resolve() for item in projects.values()}
    for proj in modules_root.rglob("*.csproj"):
        if any(part in excluded_segments for part in proj.parts):
            continue
        all_proj_dirs.add(proj.parent.resolve())
    allow_dir_names = {str(x).lower() for x in scope.get("allow_dir_names", [])}
    all_proj_dir_strs = {os.path.normcase(str(p)) for p in all_proj_dirs}
    modules_root_str = str(modules_root.resolve())
    dir_ok_cache: dict[str, bool] = {}

    def inside_project(dir_path: str) -> bool:
        cached = dir_ok_cache.get(dir_path)
        if cached is not None:
            return cached
        cur = dir_path
        ok = False
        while True:
            if os.path.normcase(cur) in all_proj_dir_strs:
                ok = True
                break
            if os.path.normcase(cur) == os.path.normcase(modules_root_str) or os.path.dirname(cur) == cur:
                break
            cur = os.path.dirname(cur)
        dir_ok_cache[dir_path] = ok
        return ok

    for dirpath, dirnames, filenames in os.walk(modules_root_str):
        rel_dir = Path(dirpath).relative_to(ROOT).as_posix()
        dirnames[:] = [
            d for d in dirnames
            if d not in excluded_segments and d.lower() not in allow_dir_names
        ]
        for filename in filenames:
            if not filename.endswith(".cs"):
                continue
            if not inside_project(dirpath):
                problems.append(f"散落 .cs（不在任何项目目录内）: {rel(Path(dirpath, filename))}")

    if problems:
        rep.fail(name, problems)
        return
    counts: dict[str, int] = {}
    for item in projects.values():
        counts[item["layer"]] = counts.get(item["layer"], 0) + 1
    summary = " / ".join(f"{k}={counts.get(k, 0)}" for k in sorted(counts))
    rep.ok(name, f"{len(projects)} 个生产项目全部归层（{summary}），无散落 .cs")


# --------------------------------------------------------------------------- onion dependencies

def compute_onion_violations() -> tuple[list[str], list[str]]:
    projects, orders, unclassified = scan_projects()
    violations: list[str] = []
    for from_rel, item in projects.items():
        from_layer = item["layer"]
        for to_rel in item["refs"]:
            to_layer = projects[to_rel]["layer"]
            if orders[from_layer] < orders[to_layer]:
                violations.append(f"{from_rel}|{to_rel}|{from_layer}|{to_layer}")
    violations.sort()
    return violations, unclassified


def read_onion_baseline() -> list[str]:
    data = read_yaml(LAYERS)
    baseline_rel = str(data.get("baseline", "non_deliverables_tools/jcca/onion-baseline.txt"))
    path = ROOT / baseline_rel
    if not path.is_file():
        return []
    entries: list[str] = []
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        entries.append(line)
    return entries


def write_onion_baseline(violations: list[str]) -> None:
    data = read_yaml(LAYERS)
    baseline_rel = str(data.get("baseline", "non_deliverables_tools/jcca/onion-baseline.txt"))
    path = ROOT / baseline_rel
    path.parent.mkdir(parents=True, exist_ok=True)
    header = [
        "# JCC-A 条例第九条：洋葱依赖存量基线（只减不增）",
        "# 格式: from_csproj|to_csproj|from_layer|to_layer",
        "# 归层规则: resources/jcca/layers.yaml；门禁: Verify-JccaRegulation.py --check-onion-dependencies",
        "# 更新: python non_deliverables_tools/scripts/Verify-JccaRegulation.py --write-onion-baseline",
        "",
    ]
    # 写 LF：Windows 上 write_text 会把 \n 转 CRLF，与仓库行尾门禁不一致。
    path.write_bytes(("\n".join(header + violations) + "\n").encode("utf-8"))
    print(f"已写入洋葱基线: {rel(path)}（{len(violations)} 条）")


def check_onion_dependencies(rep: Reporter) -> None:
    name = "JCC-A 洋葱依赖"
    try:
        violations, unclassified = compute_onion_violations()
    except (FileNotFoundError, ValueError) as exc:
        rep.fail(name, [str(exc)])
        return
    if unclassified:
        rep.fail(name, [f"未归层项目: {item}" for item in unclassified])
        return
    baseline = read_onion_baseline()
    current = set(violations)
    allowed = set(baseline)
    problems: list[str] = []
    for item in sorted(current - allowed):
        problems.append(f"新增洋葱违规（内层引用外层）: {item}")
    for item in sorted(allowed - current):
        problems.append(f"基线僵尸/已消除，请运行 --write-onion-baseline 收紧: {item}")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"0 项新增违规；存量基线 {len(allowed)} 条（只减不增）")


# --------------------------------------------------------------------------- production zero locks

def load_lock_gate_module():
    script = ROOT / "non_deliverables_tools/scripts/Verify-NoLockPrimitives.py"
    spec = importlib.util.spec_from_file_location("jcc_no_lock_primitives", script)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"无法加载 {rel(script)}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def is_test_path(rel_posix: str) -> bool:
    low = rel_posix.lower()
    if low.startswith(("test/", "tests/")):
        return True
    return any(seg.endswith("_tests") or seg.endswith(".tests") for seg in low.split("/")[:-1])


def scan_locks_like_gate(module) -> dict[str, int]:
    """与 Verify-NoLockPrimitives.scan 同口径，但先剪枝跳过目录（本地有 artifacts/obj 时不至于跑超 30s）。"""
    skip_dirs = {str(x) for x in module.SKIP_DIRS}

    def skipped(rel_posix: str) -> bool:
        return any(rel_posix == skip or rel_posix.startswith(skip + "/") for skip in skip_dirs)

    counts: dict[str, int] = {}
    root_str = str(ROOT)
    # 快速预筛：用同一组正则先在原文上探一次（命中才做逐字符去注释扫描），结果与 count_locks 等价。
    prefilter = re.compile(
        "|".join(f"(?:{p.pattern})" for p in module.LOCK_PATTERNS),
        re.MULTILINE,
    )
    for dirpath, dirnames, filenames in os.walk(root_str):
        rel_dir = Path(dirpath).relative_to(ROOT).as_posix()
        dirnames[:] = [
            d for d in dirnames
            if not skipped(d if rel_dir == "." else f"{rel_dir}/{d}")
        ]
        for filename in filenames:
            if not filename.endswith(".cs"):
                continue
            rel_file = filename if rel_dir == "." else f"{rel_dir}/{filename}"
            if skipped(rel_file):
                continue
            text = Path(dirpath, filename).read_text(encoding="utf-8", errors="replace")
            if not prefilter.search(text):
                continue
            count = module.count_locks(text)
            if count:
                counts[rel_file] = count
    return counts


def check_locks(rep: Reporter) -> None:
    name = "JCC-A 生产零锁"
    try:
        module = load_lock_gate_module()
        counts: dict[str, int] = scan_locks_like_gate(module)
    except Exception as exc:  # noqa: BLE001 - 门禁要把加载失败当失败报出
        rep.fail(name, [f"锁扫描失败: {exc}"])
        return

    # 生产代码（modules/** 非测试项目）一律零锁，不再给锁基座留豁免额度。
    production: dict[str, int] = {}
    for path, count in counts.items():
        if not path.startswith("modules/"):
            continue
        if is_test_path(path):
            continue
        production[path] = count

    if production:
        rep.fail(name, [f"生产代码含显式锁原语: {p} ({c} 处)" for p, c in sorted(production.items())])
        return
    non_prod = {p: c for p, c in counts.items() if p not in production}
    rep.ok(name, f"生产代码零显式锁；测试/Mock 存量 {len(non_prod)} 个文件 {sum(non_prod.values())} 处（见锁基线，只减不增）")


# --------------------------------------------------------------------------- state machines

def check_state_machines(rep: Reporter) -> None:
    name = "JCC-A 状态机登记"
    try:
        data = read_yaml(STATE_MACHINES)
    except (FileNotFoundError, ValueError) as exc:
        rep.fail(name, [str(exc)])
        return
    machines = data.get("state_machines", [])
    problems: list[str] = []
    seen: set[str] = set()
    mechanism_marks = {
        "generator": "[FsmStateMachine(",
        "table": "StateMachine<",
        "actor": "ActorFsm<",
    }
    for item in machines:
        mid = str(item.get("id", ""))
        if not mid:
            problems.append(f"登记项缺少 id: {item}")
            continue
        if mid in seen:
            problems.append(f"状态机 id 重复: {mid}")
        seen.add(mid)
        typ = str(item.get("type", ""))
        file_rel = str(item.get("file", ""))
        mechanism = str(item.get("mechanism", ""))
        if not typ or not file_rel or mechanism not in mechanism_marks:
            problems.append(f"{mid}: 字段不全或 mechanism 非法（{mechanism!r}）")
            continue
        path = ROOT / file_rel
        if not path.is_file():
            problems.append(f"{mid}: 文件不存在 {file_rel}")
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        if not re.search(rf"\bclass\s+{re.escape(typ)}\b", text):
            problems.append(f"{mid}: {file_rel} 中未找到类型声明 class {typ}")
        if mechanism_marks[mechanism] not in text:
            problems.append(f"{mid}: {file_rel} 中未找到 {mechanism} 机制标记 {mechanism_marks[mechanism]}")
    if problems:
        rep.fail(name, problems)
    else:
        rep.ok(name, f"{len(machines)} 个关键流程状态机登记核对通过")


# --------------------------------------------------------------------------- main

def main() -> int:
    parser = argparse.ArgumentParser(description="JCC-A 条例门禁")
    parser.add_argument("--check-registry", action="store_true", help="只校验条文与登记册对账")
    parser.add_argument("--check-layer-model", action="store_true", help="只校验归层与文件摆放")
    parser.add_argument("--check-onion-dependencies", action="store_true", help="只校验洋葱依赖基线")
    parser.add_argument("--check-locks", action="store_true", help="只校验生产代码零锁")
    parser.add_argument("--check-state-machines", action="store_true", help="只校验状态机登记")
    parser.add_argument("--write-onion-baseline", action="store_true", help="按当前源码重写洋葱依赖基线")
    args = parser.parse_args()

    if args.write_onion_baseline:
        violations, unclassified = compute_onion_violations()
        if unclassified:
            print("[FAIL] 存在未归层项目，先修复层规则:", file=sys.stderr)
            for item in unclassified:
                print(f"  - {item}", file=sys.stderr)
            return 1
        write_onion_baseline(violations)
        return 0

    selected = {
        "registry": args.check_registry,
        "layer-model": args.check_layer_model,
        "onion-dependencies": args.check_onion_dependencies,
        "locks": args.check_locks,
        "state-machines": args.check_state_machines,
    }
    run_all = not any(selected.values())
    rep = Reporter()
    if run_all or selected["registry"]:
        check_registry(rep)
    if run_all or selected["layer-model"]:
        check_layer_model(rep)
    if run_all or selected["onion-dependencies"]:
        check_onion_dependencies(rep)
    if run_all or selected["locks"]:
        check_locks(rep)
    if run_all or selected["state-machines"]:
        check_state_machines(rep)

    if rep.failures:
        print(f"JCC-A 条例门禁失败：{len(rep.failures)} 项", file=sys.stderr)
        return 1
    print("JCC-A 条例门禁通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())
