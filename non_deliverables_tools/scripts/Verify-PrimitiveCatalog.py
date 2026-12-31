#!/usr/bin/env python3
"""TASK396 门禁：非 ID 原始类型值对象目录 + 存量声明基线只减不增。

三件事：
1. 模板校验 — modules/abstractions/abstractions_primitives_shared/values/*.cs 必须符合值对象模板：
   `public readonly record struct <名>`、同文件 `<名>JsonConverter` 与 `[JsonConverter(typeof(...))]`、
   私有构造、`Value` 成员、`IsEmpty`/`IsZero`、静态工厂（Empty/Zero 或 From*）、XML 注释、禁止 implicit operator。
2. 登记表校验 — resources/jcca/primitive_catalog.yaml 与 values/*.cs 一一对应，类型名唯一。
3. 基线对账 — 与 TASK396 附录 A 同一口径（驼峰分词语义分类）扫描 modules/**/*.cs 的原始类型字段/参数声明数，
   与 non_deliverables_tools/baselines/primitive-baseline.txt 对账：
   - 任一类别计数高于基线 → 失败（禁止新增裸原始类型声明，存量只减不增）
   - 任一类别计数低于基线 → 失败（基线必须诚实，运行 --write-baseline 更新）
   - 类别缺失/新增 → 失败

用法：
    python non_deliverables_tools/scripts/Verify-PrimitiveCatalog.py
    python non_deliverables_tools/scripts/Verify-PrimitiveCatalog.py --write-baseline
"""

from __future__ import annotations

import argparse
import collections
import os
import re
import sys
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]
VALUES_DIR = ROOT / "modules/abstractions/abstractions_primitives_shared/values"
CATALOG_PATH = ROOT / "resources/jcca/primitive_catalog.yaml"
BASELINE_PATH = ROOT / "non_deliverables_tools/baselines/primitive-baseline.txt"

ALLOWED_KINDS = {"path", "time", "url", "command", "version", "hash", "secret", "size", "port", "git", "tool", "line", "mime", "percent", "token", "config", "env"}

# ---- 原始类型声明扫描（与 TASK396 附录 A / .xxx/analysis/primitive_scan.py 同口径） ----
TYPE_PAT = r"(?:string|int|long|double|float|decimal|bool|byte\[\]|DateTime|DateTimeOffset|TimeSpan|Uri)"

CATEGORIES = collections.OrderedDict([
    ("路径", {"path", "directory", "dir", "folder", "root", "filename", "location", "filepath", "dirpath", "fullpath"}),
    ("URL/端点", {"url", "uri", "endpoint", "baseurl", "baseuri", "address", "host", "hostname"}),
    ("版本", {"version", "semver"}),
    ("命令/可执行", {"command", "cmd", "executable", "exe", "script", "commandline", "shell"}),
    ("工具名", {"toolname", "tool"}),
    ("模型/供应商", {"model", "modelid", "provider", "providername", "vendor", "vendorname"}),
    ("哈希/摘要", {"hash", "sha", "digest", "checksum", "etag", "sha256", "sha1"}),
    ("时间/时长", {"timeout", "delay", "interval", "ttl", "duration", "expiry", "expire", "timestamp", "deadline", "retry", "elapsed", "age", "wait", "timeoutms", "delayms", "intervalms", "ttlms", "maxage"}),
    ("大小/容量", {"size", "bytes", "length", "capacity", "limit", "budget", "chunk", "maxsize", "minsize", "chunksize", "filesize", "bytelen", "maxbytes", "maxlength"}),
    ("端口", {"port"}),
    ("比例/权重", {"percent", "percentage", "ratio", "rate", "weight", "priority", "score", "confidence", "temperature", "topp"}),
    ("配置键", {"configkey", "settingkey", "optionkey", "fieldpath", "keyname"}),
    ("环境变量", {"env", "envvar", "environmentvariable", "envname"}),
    ("分支/提交", {"branch", "branchName", "commit", "revision", "headsha", "commitsha"}),
    ("MIME/内容类型", {"mime", "mimetype", "contenttype", "mediatype"}),
    ("扩展名", {"extension", "ext"}),
    ("模式", {"pattern", "regex", "glob", "matcher"}),
    ("凭据", {"token", "secret", "password", "apikey", "credential", "auth", "accesstoken", "refreshtoken"}),
    ("JSON/载荷", {"json", "payload", "body"}),
    ("状态/阶段", {"status", "state", "phase", "stage", "mode", "kind", "type"}),
])

MATCH_ORDER = [
    "路径", "URL/端点", "MIME/内容类型", "扩展名", "哈希/摘要", "版本", "环境变量", "配置键",
    "分支/提交", "工具名", "模型/供应商", "命令/可执行", "凭据", "JSON/载荷", "模式",
    "时间/时长", "大小/容量", "端口", "比例/权重", "状态/阶段",
]

TOKEN_RE = re.compile(r"[A-Z]+(?=[A-Z][a-z])|[A-Z]?[a-z]+|[A-Z]+|\d+")


def _tokens(name: str) -> list[str]:
    return [t.lower() for t in TOKEN_RE.findall(name)]


def _classify(name: str) -> str | None:
    lowered = re.sub(r"[_\-]", "", name.lower())
    toks = set(_tokens(name))
    low = name.lower()
    # Token 计数不是凭据：promptTokens / MaxTokens / TokenCount
    if "token" in toks and (toks & {"count", "total", "prompt", "input", "output", "max", "min", "budget", "usage", "limit"}):
        return "Token/预算计数"
    if {"api", "key"}.issubset(toks) or {"access", "token"}.issubset(toks) or {"refresh", "token"}.issubset(toks):
        return "凭据"
    for cat in MATCH_ORDER:
        for kw in CATEGORIES[cat]:
            if kw in toks or kw == lowered or (kw in low and kw in {"filepath", "dirpath", "fullpath", "baseurl", "baseuri", "commandline", "environmentvariable", "contenttype", "mimetype", "configkey", "settingkey", "optionkey", "fieldpath", "headsha", "commitsha"}):
                return cat
    return None


def _strip_comments(text: str) -> str:
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    text = re.sub(r"//[^\n]*", "", text)
    return text


def _iter_cs_files():
    modules = ROOT / "modules"
    for dirpath, dirnames, filenames in os.walk(modules):
        dirnames[:] = [d for d in dirnames if d not in ("obj", "bin")]
        for fn in filenames:
            if fn.endswith(".cs"):
                yield Path(dirpath) / fn


def scan_counts() -> dict[str, tuple[int, int]]:
    """返回 类别 -> (字段+参数声明数, 文件数)。"""
    prop_re = re.compile(
        r"\b(?:public|internal|private|protected)\s+(?:static\s+|required\s+|readonly\s+|virtual\s+|override\s+|new\s+)*"
        r"(" + TYPE_PAT + r")\??\s+([A-Za-z_]\w*)\s*(?:\{|=>)",
        re.M,
    )
    field_re = re.compile(
        r"\b(?:public|internal|private|protected)\s+(?:static\s+|readonly\s+|const\s+|volatile\s+)*"
        r"(" + TYPE_PAT + r")\??\s+([A-Za-z_]\w*)\s*(?:[;=])",
        re.M,
    )
    param_re = re.compile(
        r"(?:^|[,(])\s*(?:this\s+)?(?:in\s+|ref\s+|out\s+|params\s+)?"
        r"(" + TYPE_PAT + r")\??\s+([A-Za-z_]\w*)\s*(?=[,)])",
        re.M,
    )

    stats: dict[str, dict] = collections.defaultdict(lambda: {"decls": 0, "files": set()})
    for path in _iter_cs_files():
        try:
            raw = path.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        text = _strip_comments(raw)
        for line in text.splitlines():
            for regex in (prop_re, field_re, param_re):
                for m in regex.finditer(line):
                    name = m.group(2)
                    cat = _classify(name)
                    if cat:
                        stats[cat]["decls"] += 1
                        stats[cat]["files"].add(str(path))
    return {cat: (s["decls"], len(s["files"])) for cat, s in stats.items()}


# ---- 模板与登记表校验 ----

def check_values(errors: list[str]) -> list[str]:
    if not VALUES_DIR.is_dir():
        errors.append(f"缺少 values 目录: {VALUES_DIR.relative_to(ROOT)}")
        return []
    names: list[str] = []
    for file in sorted(VALUES_DIR.glob("*.cs")):
        text = file.read_text(encoding="utf-8")
        # values/ 下的共用规则与转换器基类文件不含值对象 struct，跳过逐一模板校验。
        if not re.search(r"\bpublic\s+readonly\s+record\s+struct\s+\w+\b", text):
            continue
        name = file.stem
        checks = [
            (rf"\bpublic\s+readonly\s+record\s+struct\s+{name}\b", "缺少 public readonly record struct <名>"),
            (rf"\[JsonConverter\(typeof\({name}JsonConverter\)\)\]", "缺少 [JsonConverter(typeof(<名>JsonConverter))]"),
            (rf"public\s+sealed\s+class\s+{name}JsonConverter\s*:\s*\w*JsonConverter<{name}>", "缺少同文件转换器类 <名>JsonConverter"),
            (rf"private\s+{name}\(", "缺少私有构造 <名>("),
            (r"public\s+\S+\s+(?:Value\b|Reveal\s*\()", "缺少 Value/Reveal 成员"),
            (r"public\s+bool\s+(?:IsEmpty|IsZero)\b", "缺少 IsEmpty/IsZero"),
            (rf"public\s+static\s+{name}\s+\w+", "缺少静态工厂（Empty/Zero/From*）"),
            (r"<summary>", "缺少 XML 注释"),
        ]
        if name == "SecretString":
            checks.extend([
                (r"\[DebuggerDisplay\(", "SecretString 缺少 DebuggerDisplay 脱敏属性"),
                (r"public\s+override\s+string\s+ToString\(\)\s*=>\s*(?:SecretString\.)?Masked\b", "SecretString 的 ToString 必须返回脱敏文本"),
            ])
            if re.search(r"public\s+\S+\s+Value\b", text):
                errors.append(f"values/{file.name}: SecretString 禁止公开 Value 属性 — 取值唯一入口为 Reveal()")
        for pattern, message in checks:
            if not re.search(pattern, text):
                errors.append(f"values/{file.name}: {message}")
        if re.search(r"\bimplicit\s+operator\b", text):
            errors.append(f"values/{file.name}: 禁止 implicit operator")
        names.append(name)
    return names


def check_catalog(names: list[str], errors: list[str]) -> None:
    if not CATALOG_PATH.is_file():
        errors.append(f"缺少值对象登记表: {CATALOG_PATH.relative_to(ROOT)}")
        return
    data = yaml.safe_load(CATALOG_PATH.read_text(encoding="utf-8")) or {}
    entries = data.get("values") or []
    seen_names: set[str] = set()
    seen_files: set[str] = set()
    for entry in entries:
        name = str(entry.get("name") or "")
        kind = str(entry.get("kind") or "")
        file_rel = str(entry.get("file") or "")
        if not name or not kind or not file_rel:
            errors.append(f"登记表条目缺 name/kind/file: {entry}")
            continue
        if name in seen_names:
            errors.append(f"登记表类型名重复: {name}")
        seen_names.add(name)
        if file_rel in seen_files:
            errors.append(f"登记表文件重复: {file_rel}")
        seen_files.add(file_rel)
        if kind not in ALLOWED_KINDS:
            errors.append(f"登记表 {name} 的 kind 不在允许集合: {kind}")
        if not (ROOT / file_rel).is_file():
            errors.append(f"登记表 {name} 的文件不存在: {file_rel}")
    src = set(names)
    for missing in sorted(src - seen_names):
        errors.append(f"values/{missing}.cs 未登记到 {CATALOG_PATH.relative_to(ROOT)}")
    for extra in sorted(seen_names - src):
        errors.append(f"登记表条目 {extra} 在 values/ 中没有对应源码文件")


# ---- 基线对账 ----

BASELINE_HEADER = (
    "# TASK396 非 ID 原始类型声明存量基线（只减不增；Verify-PrimitiveCatalog.py 对账）\n"
    "# 格式: 类别|字段+参数声明数|文件数\n"
    "# 更新: python non_deliverables_tools/scripts/Verify-PrimitiveCatalog.py --write-baseline\n\n"
)


def read_baseline() -> dict[str, tuple[int, int]]:
    result: dict[str, tuple[int, int]] = {}
    for line in BASELINE_PATH.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        parts = line.split("|")
        if len(parts) != 3:
            continue
        result[parts[0]] = (int(parts[1]), int(parts[2]))
    return result


def write_baseline(counts: dict[str, tuple[int, int]]) -> None:
    lines = [BASELINE_HEADER]
    for cat, (decls, files) in sorted(counts.items(), key=lambda kv: (-kv[1][0], kv[0])):
        lines.append(f"{cat}|{decls}|{files}\n")
    BASELINE_PATH.write_text("".join(lines), encoding="utf-8", newline="\n")


def check_baseline(counts: dict[str, tuple[int, int]], errors: list[str]) -> None:
    if not BASELINE_PATH.is_file():
        errors.append(f"缺少基线文件: {BASELINE_PATH.relative_to(ROOT)}")
        return
    base = read_baseline()
    for cat in sorted(set(base) | set(counts)):
        cur = counts.get(cat)
        old = base.get(cat)
        if cur is None:
            errors.append(f"{cat}: 基线存在但本次扫描未发现 — 基线过期，请 --write-baseline")
        elif old is None:
            errors.append(f"{cat}: 新增类别 {cur[0]} 处声明 — 基线未登记")
        elif cur[0] > old[0]:
            errors.append(f"{cat}: 原始类型声明 {old[0]} → {cur[0]}（+{cur[0] - old[0]}）超过基线 — 请改用 values/ 值对象，禁止新增裸声明")
        elif cur[0] < old[0]:
            errors.append(f"{cat}: 原始类型声明 {old[0]} → {cur[0]}（{cur[0] - old[0]}）低于基线 — 基线已过宽，请运行 --write-baseline")


def _iter_production_cs_files():
    """遍历生产 C# 文件 — 排除值对象目录自身与测试工程/测试文件。"""
    for path in _iter_cs_files():
        rel = path.relative_to(ROOT).as_posix()
        if rel.startswith("modules/abstractions/abstractions_primitives_shared/values/"):
            continue
        parts = set(path.relative_to(ROOT).parts)
        if any("_tests" in part or part == "tests" or part == "test" for part in parts):
            continue
        if path.name.endswith("Tests.cs"):
            continue
        yield path


FROZEN_ALLOWED = {"EndpointUrl", "LineRange"}


def check_value_admission(errors: list[str]) -> None:
    """值对象准入 — 新增项必须有真实生产消费点；零消费项只允许既有冻结名单。"""
    if not CATALOG_PATH.is_file():
        return
    data = yaml.safe_load(CATALOG_PATH.read_text(encoding="utf-8")) or {}
    entries = data.get("values") or []
    prod_texts = [(str(path.relative_to(ROOT)), path.read_text(encoding="utf-8", errors="ignore"))
                  for path in _iter_production_cs_files()]
    for entry in entries:
        name = str(entry.get("name") or "")
        status = str(entry.get("status") or "")
        if not name:
            continue
        pattern = re.compile(rf"\b{re.escape(name)}\b")
        consumers = [rel for rel, text in prod_texts if pattern.search(text)]
        if status == "frozen-no-consumer":
            if name not in FROZEN_ALLOWED:
                errors.append(f"值对象 {name}: 只允许既有零消费项标记 frozen-no-consumer，新增值对象必须接入真实消费点")
            continue
        if not consumers:
            errors.append(f"值对象 {name}: 缺少生产消费点 — 新增值对象必须接入真实调用链并消除重复校验")


def check_duplicate_parsing(errors: list[str]) -> None:
    """重复解析收口 — hex/URL/MIME 的公共规则只允许唯一实现，禁止在生产代码另起炉灶。"""
    for path in _iter_production_cs_files():
        rel = path.relative_to(ROOT).as_posix()
        text = path.read_text(encoding="utf-8", errors="ignore")
        if "Uri.IsHexDigit" in text and not rel.endswith("values/HexValueRules.cs"):
            errors.append(f"{rel}: 重复手写十六进制校验 — 复用 HexValueRules 或值对象 TryParse")
        if re.search(r'Uri\.TryCreate', text) and re.search(r'Scheme\s+is\s+not\s+\(\s*"http"\s+or\s+"https"\s*\)', text):
            errors.append(f"{rel}: 重复手写 http/https 校验 — 复用 HttpUrl.TryParse")
    mime_catalog = ROOT / "modules/abstractions/infrastructure/io/services/file_ops/MimeExtensionCatalog.cs"
    if mime_catalog.is_file():
        text = mime_catalog.read_text(encoding="utf-8", errors="ignore")
        if re.search(r'\bcase\s+"', text) and "MimeType.TryParse" not in text:
            errors.append("MimeExtensionCatalog.cs: 仍存在独立 switch 映射 — MIME 映射只能保留 MimeType/MimeExtensionMap 单一数据源")


def main() -> int:
    parser = argparse.ArgumentParser(description="TASK396 值对象目录与原始类型基线门禁")
    parser.add_argument("--write-baseline", action="store_true", help="按当前扫描结果重写 primitive-baseline.txt")
    args = parser.parse_args()

    counts = scan_counts()
    if args.write_baseline:
        write_baseline(counts)
        print(f"[OK] 已写入基线 {BASELINE_PATH.relative_to(ROOT)}（{len(counts)} 类）")
        return 0

    errors: list[str] = []
    names = check_values(errors)
    check_catalog(names, errors)
    check_value_admission(errors)
    check_duplicate_parsing(errors)
    check_baseline(counts, errors)

    if errors:
        print(f"[FAIL] TASK396 门禁失败：{len(errors)} 项")
        for err in errors:
            print(f"  - {err}")
        return 1
    total = sum(v[0] for v in counts.values())
    print(f"[OK] 值对象模板 {len(names)} 个通过；登记表一致；准入与重复解析检查通过；原始类型声明基线 {len(counts)} 类（{total} 处）对账通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())
