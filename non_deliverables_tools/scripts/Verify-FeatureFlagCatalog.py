#!/usr/bin/env python3
"""安全开关与阈值/参数注册表门禁 — ADR 0213。

检查 resources/config/feature_flags/*.yaml（分域目录，按 group 拆分，合并后校验）：
  1. schema_version 必须为 1；
  2. flags/thresholds/parameters 的 key 唯一、env 唯一、type 合法；
  3. flags 的 key 集合必须与 JccFeatureFlag 枚举成员一一对应；
  4. 每个 env 必须以 JCC_ 开头（防止写了没人能覆盖的开关）；
  5. thresholds 与 parameters 的每个 key 必须有 FeatureFlagCatalog.Get*("key") 消费点
     （防止 YAML 写了却没人读的孤孤立项 / 删了消费点没清 YAML）；
  6. flags 的每个 key 必须有生产消费点（JccFeatureFlag 枚举 / JccFeatureFlags 属性 / FeatureFlagCatalog.GetBool），
     且 JccFeatureFlags 必须暴露同名 *Enabled 属性；
  7. 生产代码不得用 Environment.GetEnvironmentVariable 裸读已登记开关的 env（必须走 JccFeatureFlags / Diag 门面）；
  8. 生产代码不得裸写时长字面量（TimeSpan.From*(数字) / Task.Delay(数字) / CancelAfter(数字)）；
  9. 涉及 FeatureFlagCatalog 的测试不得硬编码 Flags/Thresholds/Parameters 条目总数
     （新增开关/参数即漂移，改用 NotBeEmpty + 条目属性测试/与 JccFeatureFlag 动态对账，ADR 0235）；
 10. 行为开关必须分级（JCC-A 条例第十三条）：parent 必须指向已登记开关且无环；
     新增开关必须挂到总开关下（parent）或作为总开关带至少一个子开关，存量单级开关走
     non_deliverables_tools/jcca/flag-hierarchy-baseline.txt（只减不增，baseline_limit 硬上限）。

零第三方依赖：用极简解析器读取本文件的固定结构（单层 key:value + `- key:` 序列），
避免 pyyaml 缺失导致门禁静默空转。
严禁全仓 grep 兜底以外的宽泛匹配；30 秒内必须结束。

用法: python non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py [--json]
退出码: 0 通过 / 1 有漂移。
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
CATALOG_DIR = REPO / "resources/config/feature_flags"
TUI_PARAMS_FILE = REPO / "native_tui/resources/tui_params.yml"
TUI_SOURCE_ROOT = REPO / "native_tui"
FLAG_HIERARCHY_BASELINE = REPO / "non_deliverables_tools/jcca/flag-hierarchy-baseline.txt"
OPTIONAL_FIELDS = {"parent"}
FEATURE_FLAG_ENUM_FILE = REPO / "modules/abstractions/abstractions_primitives_shared/shared/JccFeatureFlag.cs"
FEATURE_FLAG_FACADE_FILE = REPO / "modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs"
JCC_ENV_VAR_FILE = REPO / "modules/abstractions/abstractions_primitives_configuration/src/app_data/JccEnvVar.cs"
SOURCE_ROOTS = [
    REPO / "modules",
    REPO / "native_tui",
    REPO / "native_gui",
]
ALLOWED_TYPES = {"bool", "int", "long", "double", "float", "decimal"}
TUI_ALLOWED_TYPES = {"int", "long", "double"}
TUI_CONSUMER_RE = re.compile(r'TuiParams\.Get(?:Int|Long|Double)\("([^"]+)"\)')
REQUIRED_FIELDS = {"key", "env", "type", "default", "fail_safe", "group", "description"}
SECTIONS = ("flags", "thresholds", "parameters")

# 裸写时长字面量（TimeSpan.From*(<数字>) / Task.Delay(<数字>)）检查。
# 无白名单：参数目录已下沉到 Abstractions.Primitives.Shared，全仓生产代码均可读取。
TIME_LITERAL_RE = re.compile(
    r"TimeSpan\.From(?:Seconds|Minutes|Milliseconds|Hours|Days)\(\s*[0-9]|(?:Task\.Delay|CancelAfter)\(\s*[0-9]"
)

# 测试硬编码目录总数：新增开关/阈值/参数后必然漂移（例：27→30）。
# 只约束引用 FeatureFlagCatalog 的测试文件，避免误伤其他领域集合断言。
CATALOG_COUNT_ASSERTION_RE = re.compile(
    r"\.(?:Flags|Thresholds|Parameters)(?:\.Count)?\s*\.Should\(\)\s*\.(?:HaveCount|Be)\(\s*\d+\s*[,)]",
    re.S,
)


def fail(message: str) -> None:
    """打印失败原因并以退出码 1 结束。"""
    print(f"[FAIL] {message}")
    sys.exit(1)


def parse_catalog(text: str) -> dict[str, list[dict[str, str]]]:
    """极简 YAML 解析：只认 schema_version 标量与三个`- key:`序列段。

    格式固定为：
        schema_version: 1
        flags:
          - key: X
            env: Y
            ...
    解析器忽略注释行与空行，遇到未知段跳过其内容。
    """
    result: dict[str, list[dict[str, str]]] = {s: [] for s in SECTIONS}
    schema_version: int | None = None
    current: str | None = None
    item: dict[str, str] | None = None
    for raw in text.splitlines():
        line = raw.rstrip()
        stripped = line.strip()
        if not stripped or stripped.startswith("#"):
            continue
        # 顶层标量
        m = re.match(r"^schema_version:\s*(\d+)", stripped)
        if m:
            schema_version = int(m.group(1))
            current = None
            continue
        # 段头（顶格，非缩进）——切换段前先 flush 上一项
        m = re.match(r"^([a-z_]+):\s*$", line)
        if m and not line.startswith((" ", "\t")):
            if item is not None and current is not None:
                result[current].append(item)
                item = None
            current = m.group(1) if m.group(1) in SECTIONS else None
            continue
        if current is None:
            continue
        # 序列元素起点
        m = re.match(r"^\s+-\s+key:\s*(.+?)\s*$", line)
        if m:
            if item is not None:
                result[current].append(item)
            item = {"key": m.group(1).strip().strip('"\'')}
            continue
        # 元素字段
        if item is not None:
            m = re.match(r"^\s{4}([a-z_]+):\s*(.+?)\s*$", line)
            if m and m.group(1) in REQUIRED_FIELDS | OPTIONAL_FIELDS:
                item[m.group(1)] = m.group(2).strip().strip('"\'')
    if item is not None and current is not None:
        result[current].append(item)
    if schema_version != 1:
        fail("schema_version 必须为 1")
    return result


def parse_enum_members(path: pathlib.Path) -> set[str]:
    """从 C# 枚举文件提取成员名。"""
    text = path.read_text(encoding="utf-8")
    match = re.search(r"public\s+enum\s+JccFeatureFlag\s*\{(?P<body>.*?)\n\}", text, re.S)
    if not match:
        fail(f"无法解析 JccFeatureFlag 枚举: {path}")
    return set(re.findall(r"^\s{4}([A-Z][A-Za-z0-9]*)\s*,", match.group("body"), re.M))


CONSUMER_RE = re.compile(r'FeatureFlagCatalog\.Get\w+\("([^"]+)"\)')


_SOURCE_CACHE: dict[pathlib.Path, str] | None = None


def source_texts() -> dict[pathlib.Path, str]:
    """单次扫描并缓存全部 C# 源码文本，供后续各检查复用（避免 6 次重复 rglob 超过 30s 上限）。"""
    global _SOURCE_CACHE
    if _SOURCE_CACHE is not None:
        return _SOURCE_CACHE
    cache: dict[pathlib.Path, str] = {}
    roots = [*SOURCE_ROOTS, REPO / "test"]
    for root in roots:
        if not root.exists():
            continue
        for file in root.rglob("*.cs"):
            parts = file.as_posix()
            if any(p in parts for p in ("/obj/", "/bin/", ".g.cs")):
                continue
            try:
                cache[file] = file.read_text(encoding="utf-8")
            except (OSError, UnicodeDecodeError):
                continue
    _SOURCE_CACHE = cache
    return cache


def collect_consumed_keys() -> set[str]:
    """扫描全量生产源码，收集所有 FeatureFlagCatalog.Get*("key") 的 key 集合。"""
    keys: set[str] = set()
    for file, text in source_texts().items():
        if not any(file.is_relative_to(root) for root in SOURCE_ROOTS):
            continue
        keys.update(CONSUMER_RE.findall(text))
    return keys


def iter_prod_sources() -> list[pathlib.Path]:
    """全量生产 C# 源文件（排除测试、obj/bin 与生成文件）。"""
    files: list[pathlib.Path] = []
    for root in SOURCE_ROOTS:
        if not root.exists():
            continue
        for file in root.rglob("*.cs"):
            parts = file.as_posix()
            if any(p in parts for p in ("/obj/", "/bin/", ".g.cs")):
                continue
            if any(seg == "tests" or seg.endswith("_tests") or seg.endswith(".Tests")
                   for seg in file.relative_to(REPO).parts):
                continue
            files.append(file)
    return files


def parse_jcc_env_var_members(path: pathlib.Path) -> dict[str, str]:
    """解析 JccEnvVar 枚举：返回 {成员名: env 名}（支持单行/多行特性写法）。"""
    text = path.read_text(encoding="utf-8")
    match = re.search(r"public\s+enum\s+JccEnvVar\s*\{(?P<body>.*?)\n\}", text, re.S)
    if not match:
        fail(f"无法解析 JccEnvVar 枚举: {path}")
    mapping: dict[str, str] = {}
    pending_env: str | None = None
    for raw in match.group("body").splitlines():
        line = raw.strip()
        if not line or line.startswith("//"):
            continue
        envs = re.findall(r'\[EnumValue\("([^"]+)"\)\]', line)
        if envs:
            pending_env = envs[-1]
        tail = re.sub(r"^(?:\[[^\]]*\]\s*)+", "", line).strip()
        tail_match = re.match(r"^([A-Za-z_][A-Za-z0-9_]*)\s*,?$", tail)
        if tail_match and pending_env:
            mapping[tail_match.group(1)] = pending_env
            pending_env = None
        elif not tail_match and tail and not tail.startswith("["):
            # 遇到无法识别的成员行就丢弃未消费的 env，避免错配到后面的成员
            pending_env = None
    return mapping


def verify_flag_contracts(flag_items: list[dict[str, str]]) -> None:
    """flags 生产消费点、JccFeatureFlags 属性、以及禁止裸读开关 env（ADR 0174/0213）。"""
    flag_keys = [item["key"] for item in flag_items]
    flag_envs = {item["env"]: item["key"] for item in flag_items}
    facade_text = FEATURE_FLAG_FACADE_FILE.read_text(encoding="utf-8")
    missing_props = [key for key in flag_keys if f"public static bool {key}Enabled" not in facade_text]
    if missing_props:
        fail(f"JccFeatureFlags 缺少 *Enabled 属性: {missing_props}")

    env_members = parse_jcc_env_var_members(JCC_ENV_VAR_FILE)
    flag_member_to_env = {
        member: env for member, env in env_members.items() if env in flag_envs
    }

    cached = source_texts()
    prod_texts: list[tuple[str, str]] = [
        (file.relative_to(REPO).as_posix(), cached[file])
        for file in iter_prod_sources() if file in cached
    ]

    consumed_once: set[str] = set()
    for _, text in prod_texts:
        consumed_once.update(re.findall(r"\bJccFeatureFlag\.([A-Za-z0-9_]+)\b", text))
        consumed_once.update(re.findall(r"\bJccFeatureFlags\.([A-Za-z0-9_]+)Enabled\b", text))
        consumed_once.update(re.findall(
            r'FeatureFlagCatalog\.(?:GetBool|IsEnabled)\(\s*"(?:JccFeatureFlag\.)?([A-Za-z0-9_]+)"\s*\)',
            text))
    unused_flags = [key for key in flag_keys if key not in consumed_once]
    if unused_flags:
        fail(f"flags 存在无生产消费点的孤立开关: {unused_flags}")

    get_env_re = re.compile(r"Environment\.GetEnvironmentVariable\s*\(([^)]*)\)")
    bypasses: list[str] = []
    for rel, text in prod_texts:
        for line_no, line in enumerate(text.splitlines(), 1):
            for match in get_env_re.finditer(line):
                arg = match.group(1)
                hit_env = next((env for env in flag_envs if f'"{env}"' in arg or f'\\"{env}\\"' in arg), None)
                if hit_env is None:
                    hit_env = next(
                        (env for member, env in flag_member_to_env.items() if f"JccEnvVar.{member}" in arg),
                        None,
                    )
                if hit_env is not None:
                    bypasses.append(f"{rel}:{line_no} [{flag_envs[hit_env]}/{hit_env}]")
    if bypasses:
        fail(f"生产代码裸读功能开关 env（改走 JccFeatureFlags / Diag.IsDebugLog 门面）: {bypasses[:10]}")

    literal_bool_re = re.compile(r'FeatureFlagCatalog\.GetBool\(\s*"[^"]+"\s*\)')
    literal_offenders: list[str] = []
    for rel, text in prod_texts:
        for line_no, line in enumerate(text.splitlines(), 1):
            if literal_bool_re.search(line):
                literal_offenders.append(f"{rel}:{line_no}")
    if literal_offenders:
        fail(
            "生产代码直接用字符串字面量读布尔开关（改走 JccFeatureFlags.*Enabled 或 "
            f"FeatureFlagCatalog.GetBool(JccFeatureFlag.X)）: {literal_offenders[:10]}"
        )


def read_flag_hierarchy_baseline() -> tuple[set[str], int]:
    """读取存量单级开关基线；返回 (key 集合, baseline_limit)。"""
    if not FLAG_HIERARCHY_BASELINE.is_file():
        fail(f"缺少存量单级开关基线: {FLAG_HIERARCHY_BASELINE.relative_to(REPO)}")
    entries: set[str] = set()
    limit: int | None = None
    for raw in FLAG_HIERARCHY_BASELINE.read_text(encoding="utf-8").splitlines():
        stripped = raw.strip()
        if not stripped:
            continue
        m = re.match(r"#\s*baseline_limit:\s*(\d+)", stripped)
        if m:
            limit = int(m.group(1))
            continue
        if stripped.startswith("#"):
            continue
        entries.add(stripped)
    if limit is None:
        fail(f"{FLAG_HIERARCHY_BASELINE.relative_to(REPO)} 缺少 '# baseline_limit: N'")
    return entries, int(limit)


def verify_flag_hierarchy(flag_items: list[dict[str, str]]) -> tuple[int, int]:
    """多级开关门禁（JCC-A 条例第十三条）：parent 合法无环；新增开关必须分级。"""
    by_key = {item["key"]: item for item in flag_items}
    problems: list[str] = []
    for key, item in by_key.items():
        parent = item.get("parent")
        if parent is None:
            continue
        if parent == key:
            problems.append(f"{key} 的 parent 不能指向自身")
        elif parent not in by_key:
            problems.append(f"{key} 的 parent '{parent}' 不是已登记开关")
    for key in by_key:
        seen: set[str] = set()
        cur = key
        while cur in by_key and by_key[cur].get("parent"):
            if cur in seen:
                problems.append(f"{key} 的 parent 链存在循环")
                break
            seen.add(cur)
            cur = by_key[cur]["parent"]
    if problems:
        fail("开关分级非法: " + "; ".join(problems))

    has_child = {item["parent"] for item in flag_items if item.get("parent")}
    lone = sorted(key for key, item in by_key.items() if not item.get("parent") and key not in has_child)
    baseline, limit = read_flag_hierarchy_baseline()
    zombies = sorted(baseline - set(lone))
    if zombies:
        problems.append(f"层级基线僵尸（开关已分级，请从基线移除并下调 baseline_limit）: {zombies}")
    if len(baseline) > limit:
        problems.append(f"存量单级开关基线 {len(baseline)} 条超过 baseline_limit {limit}（只减不增）")
    new_lone = sorted(set(lone) - baseline)
    if new_lone:
        problems.append(
            "新增单级孤立开关（JCC-A 第十三条要求多级：用 parent 挂到总开关，或作为总开关带至少一个子开关）: "
            f"{new_lone}"
        )
    if problems:
        fail("；".join(problems))
    hierarchy_count = sum(1 for key in by_key if by_key[key].get("parent") or key in has_child)
    return hierarchy_count, len(lone)


def verify_tui_params() -> int:
    """对账 native_tui/resources/tui_params.yml 与 TuiParams.Get* 消费点（零项目依赖的本地目录）。

    规则：条目必填 key/type/default、key 唯一、type 合法；每个声明 key 必须有消费点
    （防孤立项），每个消费点必须已声明（防运行期 `[TUI-PARAM-UNKNOWN]`）。
    """
    if not TUI_PARAMS_FILE.exists():
        fail(f"找不到 TUI 参数目录: {TUI_PARAMS_FILE}")
    entries: list[dict[str, str]] = []
    item: dict[str, str] | None = None
    for raw in TUI_PARAMS_FILE.read_text(encoding="utf-8").splitlines():
        line = raw.rstrip()
        stripped = line.strip()
        if not stripped or stripped.startswith("#"):
            continue
        m = re.match(r"^\s+-\s+key:\s*(.+?)\s*$", line)
        if m:
            if item is not None:
                entries.append(item)
            item = {"key": m.group(1).strip().strip('"\'')}
            continue
        if item is not None:
            m = re.match(r"^\s{4}([a-z_]+):\s*(.+?)\s*$", line)
            if m and m.group(1) in ("key", "type", "default"):
                item[m.group(1)] = m.group(2).strip().strip('"\'')
    if item is not None:
        entries.append(item)

    if not entries:
        fail("tui_params.yml 的 params 段不能为空")

    declared: set[str] = set()
    for index, entry in enumerate(entries):
        missing = {"key", "type", "default"} - entry.keys()
        if missing:
            fail(f"tui_params[{index}] 缺少字段 {sorted(missing)}")
        key = entry["key"]
        if key in declared:
            fail(f"tui_params key '{key}' 重复")
        if entry["type"] not in TUI_ALLOWED_TYPES:
            fail(f"tui_params.{key} 的 type '{entry['type']}' 不合法（仅支持 int/long/double）")
        declared.add(key)

    consumed: set[str] = set()
    for file, text in source_texts().items():
        if not file.is_relative_to(TUI_SOURCE_ROOT):
            continue
        if any(p in file.as_posix() for p in ("/obj/", "/bin/", ".g.cs", "/tests/")):
            continue
        consumed.update(TUI_CONSUMER_RE.findall(text))

    orphan = sorted(declared - consumed)
    undeclared = sorted(consumed - declared)
    if orphan:
        fail(f"tui_params 孤立项（无 TuiParams.Get* 消费点）: {orphan}")
    if undeclared:
        fail(f"TuiParams 读取了未声明的 key（运行期会抛错）: {undeclared}")
    return len(declared)


def strip_comments_and_strings(text: str) -> str:
    """把注释与字符串/字符字面量替换成空格，保留换行与行号（避免文案示例被误判）。

    插值字符串整体视为字符串（含 {表达式} 部分），极少数在插值洞里写时长字面量的情况不在门禁覆盖。
    """
    out: list[str] = []
    i = 0
    n = len(text)
    while i < n:
        ch = text[i]
        nxt = text[i + 1] if i + 1 < n else ""
        if ch == "/" and nxt == "/":
            while i < n and text[i] != "\n":
                out.append(" ")
                i += 1
            continue
        if ch == "/" and nxt == "*":
            out.append("  ")
            i += 2
            while i < n and not (text[i] == "*" and i + 1 < n and text[i + 1] == "/"):
                out.append("\n" if text[i] == "\n" else " ")
                i += 1
            if i < n:
                out.append("  ")
                i += 2
            continue
        prefix_len = 0
        if ch in "$@":
            j = i
            while j < n and text[j] in "$@":
                j += 1
            if j < n and text[j] == '"':
                prefix_len = j - i
        if ch == '"' or prefix_len:
            start = i
            quote_at = start + prefix_len
            verbatim = "@" in text[start:quote_at]
            raw = text[quote_at:quote_at + 3] == '"""'
            i = quote_at
            if raw:
                i += 3
                while i < n and text[i:i + 3] != '"""':
                    out.append("\n" if text[i] == "\n" else " ")
                    i += 1
                i += 3
            else:
                i += 1
                while i < n:
                    c = text[i]
                    if verbatim:
                        if c == '"':
                            if i + 1 < n and text[i + 1] == '"':
                                out.append("  ")
                                i += 2
                                continue
                            i += 1
                            break
                    else:
                        if c == "\\":
                            out.append("  ")
                            i += 2
                            continue
                        if c == '"':
                            i += 1
                            break
                    out.append("\n" if c == "\n" else " ")
                    i += 1
            continue
        if ch == "'":
            i += 1
            while i < n:
                c = text[i]
                if c == "\\":
                    out.append("  ")
                    i += 2
                    continue
                if c == "'":
                    i += 1
                    break
                out.append("\n" if c == "\n" else " ")
                i += 1
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def verify_no_hardcoded_catalog_counts() -> None:
    """禁止 FeatureFlagCatalog 测试硬编码 Flags/Thresholds/Parameters 条目总数。

    模型发现（2026-12-22）：新增 3 个开关后 FeatureFlagCatalogParametersTests 仍断言
    Flags 27 项，CI 红而本地门禁全绿。固定总数是脆弱断言，改由条目属性测试与枚举动态对账守护。
    """
    roots = [REPO / "test", *SOURCE_ROOTS]
    offenders: list[str] = []
    for file, text in source_texts().items():
        if not any(file.is_relative_to(root) for root in roots):
            continue
        rel_path = file.relative_to(REPO)
        if not file.is_relative_to(REPO / "test") and not any(
            seg == "tests" or seg.endswith("_tests") or seg.endswith(".Tests") or seg.endswith(".tests")
            for seg in rel_path.parts
        ):
            continue
        if "FeatureFlagCatalog" not in text:
            continue
        stripped = strip_comments_and_strings(text)
        for match in CATALOG_COUNT_ASSERTION_RE.finditer(stripped):
            line_no = stripped.count("\n", 0, match.start()) + 1
            offenders.append(f"{rel_path.as_posix()}:{line_no}")
    if offenders:
        fail(
            "测试硬编码开关/阈值/参数目录条目总数（新增开关即漂移）；改用 NotBeEmpty + "
            f"条目属性测试或与 JccFeatureFlag 动态对账（ADR 0235）: {offenders[:10]}"
        )


def verify_time_literals() -> None:
    """禁止在生产代码裸写时长字面量：所有时长须走 FeatureFlagCatalog.GetTimeSpan / TuiParams。"""
    offenders: list[str] = []
    for file, text in source_texts().items():
        if not any(file.is_relative_to(root) for root in SOURCE_ROOTS):
            continue
        parts = file.as_posix()
        if any(p in parts for p in ("/obj/", "/bin/", ".g.cs")):
            continue
        if any(seg == "tests" or seg.endswith("_tests") or seg.endswith(".Tests")
               for seg in file.relative_to(REPO).parts):
            continue
        if not any(marker in text for marker in ("TimeSpan.From", "Task.Delay", "CancelAfter")):
            continue
        rel = file.relative_to(REPO).as_posix()
        stripped = strip_comments_and_strings(text)
        for line_no, line in enumerate(stripped.splitlines(), 1):
            if TIME_LITERAL_RE.search(line):
                offenders.append(f"{rel}:{line_no}")
    if offenders:
        fail(f"发现未接 YAML 的时长字面量（{len(offenders)} 处，改用 FeatureFlagCatalog.GetTimeSpan / 登记参数）: {offenders[:10]}")


def load_catalog() -> tuple[dict[str, list[dict[str, str]]], list[pathlib.Path]]:
    """读取分域目录并合并各段（跨文件重复 key/env 由 main 统一判红）。"""
    files = sorted(CATALOG_DIR.glob("*.yaml"))
    if not files:
        fail(f"找不到开关目录分域文件: {CATALOG_DIR}/*.yaml")
    merged: dict[str, list[dict[str, str]]] = {s: [] for s in SECTIONS}
    for file in files:
        document = parse_catalog(file.read_text(encoding="utf-8"))
        for section in SECTIONS:
            merged[section].extend(document[section])
    return merged, files


def main() -> None:
    """执行全部检查。"""
    document, catalog_files = load_catalog()
    consumed_keys = collect_consumed_keys()
    enum_members = parse_enum_members(FEATURE_FLAG_ENUM_FILE)

    all_keys: set[str] = set()
    envs: set[str] = set()
    for section in SECTIONS:
        items = document[section]
        if not items:
            fail(f"{section} 必须是非空列表")
        for index, item in enumerate(items):
            missing = REQUIRED_FIELDS - item.keys()
            if missing:
                fail(f"{section}[{index}] 缺少字段 {sorted(missing)}")
            key, env = item["key"], item["env"]
            if key in all_keys:
                fail(f"key '{key}' 重复（跨段也不允许）")
            if env in envs:
                fail(f"env '{env}' 重复")
            all_keys.add(key)
            envs.add(env)
            if item["type"] not in ALLOWED_TYPES:
                fail(f"{section}.{key} 的 type '{item['type']}' 不合法")
            if not env.startswith("JCC_"):
                fail(f"{section}.{key} 的 env '{env}' 必须以 JCC_ 开头")
            if item["fail_safe"] not in ("true", "false"):
                fail(f"{section}.{key} 的 fail_safe 必须是 true/false")
            # thresholds 与 parameters 必须都有 FeatureFlagCatalog.Get*("key") 消费点。
            if section in ("thresholds", "parameters") and key not in consumed_keys:
                fail(f"{section}.{key} 没有 FeatureFlagCatalog.Get*(\"{key}\") 消费点（孤立项或消费点被删除）")

    declared_flags = {item["key"] for item in document["flags"]}
    if declared_flags != enum_members:
        missing = sorted(enum_members - declared_flags)
        extra = sorted(declared_flags - enum_members)
        fail(f"flags 与 JccFeatureFlag 枚举不一致；缺少={missing}，多出={extra}")

    verify_flag_contracts(document["flags"])
    hierarchy_count, lone_count = verify_flag_hierarchy(document["flags"])
    verify_no_hardcoded_catalog_counts()
    tui_count = verify_tui_params()
    verify_time_literals()
    summary = (
        f"[OK] 开关目录通过：{len(document['flags'])} 开关（多级 {hierarchy_count} / 单级存量基线 {lone_count}）/ "
        f"{len(document['thresholds'])} 阈值 / {len(document['parameters'])} 参数 / "
        f"{tui_count} TUI 参数（分域 {len(catalog_files)} 文件）"
    )
    if "--json" in sys.argv:
        print(json.dumps({"ok": True, **{k: len(v) for k, v in document.items()},
                          "tui_params": tui_count, "hierarchy": hierarchy_count, "lone_baseline": lone_count}, ensure_ascii=False))
    else:
        print(summary)


if __name__ == "__main__":
    main()
