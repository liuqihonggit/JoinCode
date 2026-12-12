#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把「相对于上一版组件缓存，哪些组件的内容变了」解析成「哪些需要重编 + 重打包」。

背景（ADR 0187 腿 A）：`build` job 为了产出组件包，会把 Pack.slnx 的 147 个工程全量编一遍
（实测 141s）、再把 129 个组件全量打包（20s）。可是一次普通改动的 PR 往往只碰 1~3 个模块，
其余 120+ 个组件与上一版逐字节相同 —— 它们不需要重编，直接沿用缓存里的 nupkg。

## 为什么基线必须是「缓存里的哈希清单」，不是 PR 的 base commit

第一版按 `git diff base..head` 判定，本地实测直接撞上假绿：PR 只改 `modules/tools/gh/`，
而缓存里的 `JoinCode.Abstractions.Primitives.Tools` 是**若干个 commit 之前**打的，
不含 `TrashDirectoryCatalog`，于是

    GitHubToolHandlers.P4.cs(942,106): error CS0103: 当前上下文中不存在名称"TrashDirectoryCatalog"

这正是 ADR 0187 背景里那个 CS0117 的同一形态：**缓存会落后 base 多个 commit**，
而 `git diff` 看不见这中间的漂移。所以判定必须拿「缓存里那份清单」当基线：

    受影响集 = { 组件 : hash(当前源码) != hash(缓存清单) }

`component-hashes.json` 随 component-pkg 缓存一起保存/恢复（CI 里加进 cache path）。

## 判定原则（宁可全量，不要假绿）

1. 全局构建输入变化 → 全量（`Directory.Build.*`、`Directory.Packages.props`、`global.json`、
   `nuget.config`、`build/sln/*.slnx`、`build/component-packages.json`、`modules/generators/**`）
2. 单个 Pack 工程的内容变化 → 该工程受影响
3. 反向闭包（谁引用我）**按变化类别分级**（见下节）
4. 没有缓存清单（首次 / 缓存被清 / 清单 schema 升级）→ 全量
5. 编译集过大 → 全量，省得算半天还更慢

## 反向闭包为什么要分级（2026-12-08 收紧）

反向闭包的唯一理由是**公共签名漂移**：A 的签名变了而 C 不重编，C 的 DLL 仍按旧 A 编译，
运行期 MissingMethodException。这是"该重建的漏了"唯一能发作的形态。

但**嵌入资源不产生 IL 签名**。改 `resources/prompts/templates/*.yml`（`EmbeddedResource`）
只会改 A 自己程序集里的资源流，A 的公开类型/方法一个都没动，C 完全没有重编的必要。
旧版不分青红皂白一律加反向闭包，于是「改一句提示词」被判成 full（实测 build 段 183s）。

所以每个工程的内容指纹拆成四份，按「是否可能改签名」分级：

| 指纹 | 覆盖 | 变化时 |
|------|------|--------|
| `c` 代码 | 工程目录内 `*.cs` / `*.csproj` | 有引用方 → **全量**；无引用方（叶）→ 只编自己 |
| `a` 生成器输入 | `AdditionalFiles` 声明的 `resources/**` | 同上 |
| `e` 嵌入资源 | `EmbeddedResource` 声明的 `resources/**` + 工程目录内其它文件 | **只重编自己** |
| `h` 聚合 | 上述三者 | 判定「是否受影响」 |

`AdditionalFiles` 为什么仍算签名风险：源码生成器拿它当输入，可能据此生成**公开成员**
（如 `NodeBindingGenerator` 从 `composition/nodes/*.yaml` 生成节点目录类）。资源变了而 C 不重编，
C 可能引用到已不存在的生成成员 —— 那会在编译期红（不是假绿），但保守起见仍按签名风险处理。

`EmbeddedResource` 则确定安全：MSBuild 把文件塞进程序集的资源流，与类型系统无关。

### 为什么签名风险变化不能「把引用方一起编」（2026-12-12 收紧）

packed 模式下引用走的是**组件包**（`PackageReference` + `UsePackedComponents=true`），
包版本恒 `1.0.0`，restore 在编译开始前就锁定了本阶段还没打包的旧程序集。
于是「被引用方 + 引用方」塞进同一个编译集时，引用方实际是按**旧签名**编译：

- 用到新成员 → 假红（实测 PR #989：`Slash` 报 `IHookConfigurationManager` 无 `GetLoadDiagnostics`，
  而该接口就在同一编译集里刚改过）；
- 没用到新成员 → 更糟，假绿：打包出去的引用方仍是旧 DLL，运行期 `MissingMethodException`。

两阶段打包（编 → 打 → 清 `.nuget` 里的同版本包 → 再 restore → 再编引用方）能保住增量，
但要在中途做包淘汰，脆弱且与「版本恒 1.0.0」的既有约束互斥。按本文件开篇原则
「宁可全量，不要假绿」，签名风险变化一律全量：代价是一次 ≈90s 的编译，换的是缓存内容
与这版源码逐字节一致。嵌入资源变化不受影响，「改一句提示词不付编译税」的收益仍在。

## resources 为什么要按归属算，而不是整体当全局输入

旧版把 `resources/**` 整个塞进全局指纹，理由是「源生成器输入」。但实测 229 个文件里
213 个是被具体 csproj 用 `EmbeddedResource`/`AdditionalFiles` **显式声明**的（本仓没有
`Directory.Build.props` 级的 resources 通配，源码生成器也一律走 `AdditionalTextsProvider`，
不读硬编码路径）。既然归属是显式的，就应当按归属计入组件指纹 —— 改哪个资源就只动哪个组件。

未归属的 16 个文件（policies/*.yaml 被不在 Pack.slnx 里的分组 exe 引用、README.md、
honesty/checklist.yaml 等）**不进入任何组件包**，变化不需要重编组件，只列进诊断供人核对。

## 输出

  artifacts/ci/mode.txt               full | incremental
  artifacts/ci/affected-projects.txt  受影响工程（仓库相对路径）
  artifacts/ci/compile-set.txt        要编译 + 重打包的 Pack 工程（含反向闭包）
  artifacts/ci/compile-set.slnx       同上，给 dotnet build/pack 直接吃
  artifacts/ci/component-hashes.json  当前源码的指纹清单（覆盖写，随缓存保存供下次比对）
  artifacts/ci/affected.json          人类可读的判定明细

## 用法

  python non_deliverables_tools/scripts/Resolve-AffectedComponents.py            # CI：比对 + 更新清单
  python non_deliverables_tools/scripts/Resolve-AffectedComponents.py --verify   # 自检
  python non_deliverables_tools/scripts/Resolve-AffectedComponents.py --write-hashes  # 只刷新清单
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import pathlib
import re
import sys

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT_DIR = REPO_ROOT / "artifacts" / "ci"
HASHES_PATH = OUT_DIR / "component-hashes.json"
PACK_SLNX = REPO_ROOT / "build" / "sln" / "JoinCode.Pack.slnx"

# 清单 schema 版本。结构变更时递增 —— 旧清单会被判为「无清单」而走一次全量，
# 换来此后判定语义的确定性（比"尽力兼容旧格式"更不容易出假绿）。
SCHEMA = 2

# 全局构建输入：变化即全量。这些要么改变构建语义，要么是所有组件的共同输入。
GLOBAL_INPUTS = (
    "Directory.Build.props",
    "Directory.Build.targets",
    "Directory.Packages.props",
    "global.json",
    "nuget.config",
)
GLOBAL_INPUT_DIRS = (
    # 全局 Analyzer / SourceGenerator：它们的输出会进任意组件的编译结果，
    # 改一行规则就可能改变所有组件的 IL。改这里退化为全量是对的。
    "modules/generators",
)
# 工程清单 / 组件清单：变了意味着「有哪些组件」本身变了，必须全量重算。
GLOBAL_INPUT_GLOBS = (
    "build/sln/*.slnx",
    "build/component-packages.json",
)

# 指纹计算时跳过的路径段（构建产物、归档、VCS）
EXCLUDE_SEGMENTS = {"bin", "obj", ".xxx", ".git", ".vs", "node_modules", "artifacts"}

# 阈值：编译集大到这个程度，全量反而更省
FULL_IF_COMPILE = 107
FULL_IF_AFFECTED = 20

GLOBAL_KEY = "__global__"

# 参与编译、可能改变公共签名的扩展名。`.csproj` 也算：改引用/编译项会改变输出面。
CODE_SUFFIXES = (".cs", ".csproj")

# 单个文件内容的 sha256 缓存（同一 resources 文件可能被多个工程引用）
_DIGEST_CACHE: dict[pathlib.Path, str] = {}


def load_pack_projects() -> dict[pathlib.Path, str]:
    """读 Pack.slnx，返回 {工程绝对路径: 仓库相对路径}。"""
    if not PACK_SLNX.is_file():
        raise SystemExit(f"缺少 {PACK_SLNX}")
    text = PACK_SLNX.read_text(encoding="utf-8")
    base = PACK_SLNX.parent
    out: dict[pathlib.Path, str] = {}
    for rel in re.findall(r'<Project Path="([^"]+)"', text):
        proj = (base / rel.replace("\\", "/")).resolve()
        out[proj] = proj.relative_to(REPO_ROOT).as_posix()
    return out


def is_excluded(path: pathlib.Path) -> bool:
    return any(part in EXCLUDE_SEGMENTS for part in path.parts)


def rel_of(path: pathlib.Path) -> str:
    try:
        return path.relative_to(REPO_ROOT).as_posix()
    except ValueError:
        return path.as_posix()


def file_digest(path: pathlib.Path) -> str:
    cached = _DIGEST_CACHE.get(path)
    if cached is not None:
        return cached
    h = hashlib.sha256()
    try:
        h.update(path.read_bytes())
        value = h.hexdigest()
    except OSError:
        value = "<unreadable>"
    _DIGEST_CACHE[path] = value
    return value


def walk_files(root: pathlib.Path):
    if not root.exists():
        return
    for f in root.rglob("*"):
        if f.is_file() and not is_excluded(f.relative_to(REPO_ROOT)):
            yield f


def digest_entries(entries: dict[str, str]) -> str:
    """把 {相对路径: 内容哈希} 折成一个聚合指纹（路径也参与，重命名必须算变化）。"""
    h = hashlib.sha256()
    for key in sorted(entries):
        h.update(key.encode("utf-8"))
        h.update(b"\0")
        h.update(entries[key].encode("utf-8"))
        h.update(b"\0")
    return h.hexdigest()


def glob_to_regex(pattern: str) -> re.Pattern[str]:
    """MSBuild 通配语义 → 正则。

    `**/` 匹配零层或多层目录（`a/**/b.yml` 要能匹配 `a/b.yml`），`*` 不跨目录，
    `?` 匹配单字符。直接套 fnmatch 会让 `*` 跨目录，把「只属于 A 的资源」误判给 B。
    """
    out: list[str] = []
    i = 0
    while i < len(pattern):
        if pattern.startswith("**/", i):
            out.append("(?:.*/)?")
            i += 3
        elif pattern.startswith("**", i):
            out.append(".*")
            i += 2
        elif pattern[i] == "*":
            out.append("[^/]*")
            i += 1
        elif pattern[i] == "?":
            out.append("[^/]")
            i += 1
        else:
            out.append(re.escape(pattern[i]))
            i += 1
    return re.compile("^" + "".join(out) + "$")


def parse_resource_refs(proj: pathlib.Path) -> list[tuple[str, re.Pattern[str], str]]:
    """解析 csproj 里对 `resources/**` 的显式声明，返回 [(item 类型, 正则, 原始模式)]。

    只认 `<X Include="...resources/..." />` 形式 —— 本仓没有 `Directory.Build.props`
    级的 resources 通配，也没有生成器读硬编码路径（一律走 AdditionalTextsProvider）。
    """
    text = proj.read_text(encoding="utf-8-sig", errors="replace")
    out: list[tuple[str, re.Pattern[str], str]] = []
    for match in re.finditer(r'<(\w+)\s+Include="([^"]*resources/[^"]*)"', text):
        item = match.group(1)
        raw = match.group(2).replace("$(RepoRoot)", "").replace("\\", "/")
        # 去掉 %(Filename) 这类元数据引用（只影响 LogicalName，不影响文件集合）
        raw = re.sub(r"%\([^)]*\)", "", raw).lstrip("/")
        if not raw.startswith("resources/"):
            continue
        out.append((item, glob_to_regex(raw), raw))
    return out


def build_resource_ownership(
    projects: dict[pathlib.Path, str],
) -> tuple[dict[str, dict[str, set[pathlib.Path]]], list[str]]:
    """把 resources 下的每个文件归属到声明它的 Pack 工程。

    返回 ({资源相对路径: {"embed": {工程}, "additional": {工程}}}, 未归属资源列表)。
    """
    # 先收集所有 Pack 工程的声明模式，再对当前 resources 文件逐个匹配。
    # 必须"按模式匹配当前文件"而不是"按当前文件展开模式"—— 否则新增一个资源文件时
    # 没有任何工程会认领它（模式展开发生在上一次，新文件不在列表里）。
    patterns: list[tuple[pathlib.Path, str, re.Pattern[str]]] = []
    for proj in projects:
        for item, regex, raw in parse_resource_refs(proj):
            patterns.append((proj, item, regex))

    owners: dict[str, dict[str, set[pathlib.Path]]] = {}
    unowned: list[str] = []
    for res in walk_files(REPO_ROOT / "resources"):
        rel = rel_of(res)
        embed: set[pathlib.Path] = set()
        additional: set[pathlib.Path] = set()
        for proj, item, regex in patterns:
            if not regex.match(rel):
                continue
            if "AdditionalFiles" in item:
                additional.add(proj)
            else:
                embed.add(proj)
        if embed or additional:
            owners[rel] = {"embed": embed, "additional": additional}
        else:
            unowned.append(rel)
    return owners, sorted(unowned)


def global_files() -> list[pathlib.Path]:
    files: list[pathlib.Path] = []
    for name in GLOBAL_INPUTS:
        p = REPO_ROOT / name
        if p.is_file():
            files.append(p)
    for name in GLOBAL_INPUT_DIRS:
        files.extend(walk_files(REPO_ROOT / name))
    for pattern in GLOBAL_INPUT_GLOBS:
        base, _, leaf = pattern.rpartition("/")
        for p in sorted((REPO_ROOT / base).glob(leaf)):
            if p.is_file():
                files.append(p)
    return files


def discover_external_projects(projects: dict[pathlib.Path, str]) -> dict[pathlib.Path, str]:
    """Pack 工程引用、但本身不在 Pack.slnx 里的工程。

    这些工程的源码会被编进 Pack 工程的产物（源码模式下 ProjectReference 直接编），
    但它们的目录不在任何 Pack 工程目录里 —— 不监控就等于留了一个「改了却不重编」的口子。
    实测当前只有 `modules/tools/github_client`（gh 的 REST 客户端，引用未成对声明），
    而 `modules/generators/**` 已被全局输入覆盖。

    处理方式是**保守退化为全量**：它们不进 Pack，算不出可信的编译集（改它要重编谁，
    取决于引用它的 Pack 工程及其反向闭包，而它自己又可能被非 Pack 工程引用），
    所以只监控、不精确归属 —— 变化即全量重打。加新外部引用时请同步这里。
    """
    out: dict[pathlib.Path, str] = {}
    for proj in projects:
        for ref in parse_project_refs(proj):
            if ref in projects or not ref.is_file():
                continue
            rel = rel_of(ref)
            # 全局输入目录（generators）已经在别处监控，不重复计
            if any(rel.startswith(d + "/") for d in GLOBAL_INPUT_DIRS):
                continue
            out[ref] = rel
    return out


def compute_hashes(
    projects: dict[pathlib.Path, str],
    owners: dict[str, dict[str, set[pathlib.Path]]],
    externals: dict[pathlib.Path, str] | None = None,
) -> tuple[dict[str, dict[str, str]], dict[str, str], dict[str, str]]:
    """返回 (工程指纹表, 全局输入逐文件哈希, Pack 外被引用工程的逐文件哈希)。

    工程指纹：`{"h": 聚合, "c": 代码, "a": 生成器输入, "e": 嵌入资源}`。
    """
    per_project: dict[str, dict[str, str]] = {}
    for proj, rel in projects.items():
        code: dict[str, str] = {}
        embed: dict[str, str] = {}
        additional: dict[str, str] = {}

        for f in walk_files(proj.parent):
            name = rel_of(f)
            if name.endswith(CODE_SUFFIXES):
                code[name] = file_digest(f)
            else:
                embed[name] = file_digest(f)

        for res_rel, who in owners.items():
            if proj in who["embed"]:
                embed[res_rel] = file_digest(REPO_ROOT / res_rel)
            if proj in who["additional"]:
                additional[res_rel] = file_digest(REPO_ROOT / res_rel)

        per_project[rel] = {
            "h": digest_entries({**code, **additional, **embed}),
            "c": digest_entries(code),
            "a": digest_entries(additional),
            "e": digest_entries(embed),
        }

    gfiles = global_files()
    global_detail = {rel_of(p): file_digest(p) for p in gfiles}

    extra_detail: dict[str, str] = {}
    for proj in (externals or {}):
        for f in walk_files(proj.parent):
            extra_detail[rel_of(f)] = file_digest(f)
    return per_project, global_detail, extra_detail


def load_previous_state() -> tuple[str, dict[str, dict[str, str]] | None, str, dict[str, str] | None]:
    """读上一版清单，返回 (全局指纹, 工程指纹表, 外部工程指纹, 全局逐文件哈希)。

    清单缺失 / 损坏 / schema 不符 → 全部返回空（触发一次全量）。
    """
    if not HASHES_PATH.is_file():
        return "", None, "", None
    try:
        data = json.loads(HASHES_PATH.read_text(encoding="utf-8"))
    except (json.JSONDecodeError, OSError):
        return "", None, "", None
    if not isinstance(data, dict) or data.get("__schema__") != SCHEMA:
        return "", None, "", None
    projects = data.get("__projects__")
    if not isinstance(projects, dict):
        return "", None, "", None
    global_detail = data.get("__global_files__")
    return (
        data.get(GLOBAL_KEY, ""),
        projects,
        data.get("__externals__", ""),
        global_detail if isinstance(global_detail, dict) else None,
    )


def parse_project_refs(proj: pathlib.Path) -> list[pathlib.Path]:
    """解析 csproj 的 ProjectReference。

    条件引用（源码/包成对，ADR 0187 腿 B）在这里**不区分条件**：源码模式下它会参与，
    所以边一律计入 —— 反向闭包宁可多算，少算就是假绿。
    """
    text = proj.read_text(encoding="utf-8-sig", errors="replace")
    refs: list[pathlib.Path] = []
    for match in re.finditer(r"<ProjectReference\b[^>]*/>", text):
        include = re.search(r'Include="([^"]+)"', match.group(0))
        if not include:
            continue
        raw = include.group(1).replace("\\", "/")
        if not raw.endswith(".csproj"):
            continue
        if "$(RepoRoot)" in raw:
            target = (REPO_ROOT / raw.replace("$(RepoRoot)", "").lstrip("/")).resolve()
        elif "$(MSBuildThisFileDirectory)" in raw:
            target = (proj.parent / raw.replace("$(MSBuildThisFileDirectory)", ".").lstrip("/")).resolve()
        else:
            target = (proj.parent / raw).resolve()
        refs.append(target)
    return refs


def build_graph(projects: dict[pathlib.Path, str]) -> dict[pathlib.Path, list[pathlib.Path]]:
    return {p: [r for r in parse_project_refs(p) if r in projects] for p in projects}


def reverse_closure(graph: dict[pathlib.Path, list[pathlib.Path]], seeds: set[pathlib.Path]) -> set[pathlib.Path]:
    """反向闭包：引用了 seeds 的 Pack 工程（谁引用我）—— 必须一起重编。"""
    rev: dict[pathlib.Path, set[pathlib.Path]] = {}
    for proj, refs in graph.items():
        for ref in refs:
            rev.setdefault(ref, set()).add(proj)
    seen: set[pathlib.Path] = set()
    stack = list(seeds)
    while stack:
        cur = stack.pop()
        if cur in seen:
            continue
        seen.add(cur)
        stack.extend(rev.get(cur, ()))
    return seen


def classify_change(prev: dict[str, str], cur: dict[str, str]) -> str:
    """返回 `code` / `additional` / `embed` / `none`。

    `code` 与 `additional` 都可能改变公共签名（前者直接改 IL，后者改生成器的输出面），
    只有 `embed` 确定不影响类型系统 —— 这是跳过反向闭包的唯一依据。
    """
    if prev.get("h") == cur.get("h"):
        return "none"
    if prev.get("c") != cur.get("c"):
        return "code"
    if prev.get("a") != cur.get("a"):
        return "additional"
    return "embed"


def resolve(
    projects: dict[pathlib.Path, str],
    graph: dict[pathlib.Path, list[pathlib.Path]],
    current: dict[str, dict[str, str]],
    current_global: dict[str, str],
    previous: dict[str, dict[str, str]] | None,
    previous_global: str,
    unowned_resources: list[str] | None = None,
    current_extra: dict[str, str] | None = None,
    previous_extra: str = "",
    previous_global_detail: dict[str, str] | None = None,
) -> dict:
    rel_to_proj = {rel: p for p, rel in projects.items()}
    global_now = digest_entries(current_global)
    extra_now = digest_entries(current_extra or {})

    affected_rel: list[str] = []
    kind_by_rel: dict[str, str] = {}

    if previous is None:
        mode, reason = "full", "没有可用的上一版清单（首次运行 / 缓存被清 / schema 升级）"
    elif previous_global != global_now:
        mode, reason = "full", "全局构建输入变化（构建语义 / 生成器 / 工程清单）"
    elif previous_extra != extra_now:
        mode, reason = "full", "Pack 外被引用工程变化（算不出可信编译集，保守全量）"
    else:
        for rel in projects.values():
            before = previous.get(rel)
            if before is None:
                # 清单里没有 = 新增工程
                kind_by_rel[rel] = "code"
                affected_rel.append(rel)
                continue
            kind = classify_change(before, current[rel])
            if kind != "none":
                kind_by_rel[rel] = kind
                affected_rel.append(rel)
        affected_rel.sort()
        if not affected_rel:
            # 清单、全局输入、外部工程三者全一致 = 缓存里的 nupkg 与 exe 就是这版源码的产物。
            # 此时**不需要任何编译**（Pack.slnx 已含 JoinCode / Engine / Hub / MockServer，
            # 产物输入全在监控面内）。这就是 reuse 模式的正确性前提，由 verify 的第 10 条断言守着。
            mode, reason = "reuse", "清单、全局输入、外部工程全部一致 —— 直接复用缓存产物，无需编译"
        else:
            mode = "incremental"
            reason = f"{len(affected_rel)} 个工程内容变化"

    affected = {rel_to_proj[r] for r in affected_rel if r in rel_to_proj}
    rev: set[pathlib.Path] = set()
    compile_set: set[pathlib.Path] = set()

    if mode == "incremental":
        # 只有「可能改公共签名」的工程才需要把引用方拉进编译集；
        # 纯嵌入资源变化只重编自己（理由见文件头「反向闭包为什么要分级」）。
        signature_risky = {rel_to_proj[r] for r in affected_rel if kind_by_rel.get(r) != "embed"}
        rev = reverse_closure(graph, signature_risky)
        callers = rev - signature_risky
        if signature_risky and callers:
            # packed 模式下引用方拿到的是**组件包**，而包版本恒 1.0.0：本阶段新编出来的
            # 程序集还没打包，restore 早已按旧包锁定，于是「引用方 + 被引用方」塞进同一个
            # 编译集时，引用方实际是按旧签名编译的。签名一变就成了假红（实测 PR #989：
            # Slash 报 IHookConfigurationManager 无 GetLoadDiagnostics，而该接口就在本集里
            # 刚改过），若恰好没用到新成员则更糟 —— 假绿，打包出去的引用方仍是旧 DLL。
            # 与其两阶段打包（要在中途清 .nuget 里的同版本包），不如按本文件的开篇原则
            # 「宁可全量，不要假绿」退回全量。嵌入资源变化不受影响，仍然只重编自己。
            mode, reason = (
                "full",
                f"签名风险变化需要引用方重编，但首个编译集里引用方只能按旧包编译"
                f"（引用方 {len(callers)} 个）",
            )
            rev = set()
        compile_set = affected | rev
        if mode == "incremental":
            if len(affected) >= FULL_IF_AFFECTED:
                mode, reason = "full", f"受影响工程过多（{len(affected)} 个）：{reason}"
            elif len(compile_set) >= FULL_IF_COMPILE:
                mode, reason = "full", f"编译集接近全量（{len(compile_set)}/{len(projects)} 个工程）"
            else:
                kinds = {k: sum(1 for v in kind_by_rel.values() if v == k) for k in ("code", "additional", "embed")}
                reason = (
                    f"{reason}（代码 {kinds['code']} / 生成器输入 {kinds['additional']} / 嵌入资源 {kinds['embed']}）；"
                    f"反向引用方 {len(rev - affected)} 个 → 编译集 {len(compile_set)}/{len(projects)}"
                )
        if mode == "full":
            compile_set = set()

    def rel(p: pathlib.Path) -> str:
        return str(p.relative_to(REPO_ROOT)).replace("\\", "/")

    # 诊断：全局输入变化时指出**具体哪些文件**变了。旧版只说"全局构建输入变化"，
    # 排查时只能挨个猜（实测为了定位一次 full 花了两轮 API 调用）。
    global_changed: list[str] = []
    if previous_global_detail is not None and previous_global != global_now:
        for name, digest in sorted(current_global.items()):
            if previous_global_detail.get(name) != digest:
                global_changed.append(name)
        for name in sorted(set(previous_global_detail) - set(current_global)):
            global_changed.append(f"{name}（已删除）")

    return {
        "mode": mode,
        "reason": reason,
        "affected": sorted(affected_rel),
        "affected_kinds": {k: kind_by_rel[k] for k in sorted(kind_by_rel)},
        "reverse": sorted(rel(p) for p in rev - affected),
        "compile_set": sorted(rel(p) for p in compile_set),
        "pack_projects": len(projects),
        "global_changed": global_changed,
        "unowned_resources": list(unowned_resources or []),
    }


def write_outputs(
    result: dict,
    current: dict[str, dict[str, str]],
    current_global: dict[str, str],
    current_extra: dict[str, str],
) -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    (OUT_DIR / "mode.txt").write_text(result["mode"] + "\n", encoding="utf-8")
    (OUT_DIR / "affected-projects.txt").write_text(
        "\n".join(result["affected"]) + ("\n" if result["affected"] else ""), encoding="utf-8"
    )
    (OUT_DIR / "compile-set.txt").write_text(
        "\n".join(result["compile_set"]) + ("\n" if result["compile_set"] else ""), encoding="utf-8"
    )
    # 编译集 slnx：`dotnet build`/`pack` 一次只接一个 sln/proj，逐个起进程在几十个工程时
    # 光启动开销就要一分钟；生成临时 slnx 让 MSBuild 自己排图（-m 并行仍然有效）。
    lines = ["<Solution>"]
    for rel_path in result["compile_set"]:
        lines.append(f'  <Project Path="../../{rel_path}" />')
    lines.append("</Solution>")
    (OUT_DIR / "compile-set.slnx").write_text("\n".join(lines) + "\n", encoding="utf-8")
    (OUT_DIR / "affected.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    payload = {
        "__schema__": SCHEMA,
        GLOBAL_KEY: digest_entries(current_global),
        "__externals__": digest_entries(current_extra),
        "__global_files__": current_global,
        "__projects__": current,
    }
    HASHES_PATH.write_text(
        json.dumps(payload, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8"
    )


def verify(
    projects: dict[pathlib.Path, str],
    graph: dict[pathlib.Path, list[pathlib.Path]],
    owners: dict[str, dict[str, set[pathlib.Path]]],
    unowned: list[str],
    externals: dict[pathlib.Path, str],
) -> int:
    """门禁：断言判定逻辑不会漏掉该重打包的工程。

    这道闸守的是「判得太窄 = 假绿」。判得太宽只是浪费机时，不会有别的信号暴露，
    所以每条断言都对应一种「少编了却全绿」的具体形态。
    """
    failures: list[str] = []

    # 1. 引用图非空 —— slnx 解析退化时这里必须红
    edges = sum(len(v) for v in graph.values())
    if len(projects) < 100:
        failures.append(f"Pack 工程只解析到 {len(projects)} 个，疑似 slnx 解析退化")
    if edges == 0:
        failures.append("引用图为空：csproj 解析失败或所有工程都没有 ProjectReference")

    # 2. resources 归属覆盖率。归属靠 csproj 里的通配模式，模式解析退化（比如只认字面量
    #    路径、漏了 `**` 语义）会让大量资源变成"未归属"→ 改了它们不重编任何组件 → 假绿。
    #    这条断言就是那个退化的报警器。
    owned = len(owners)
    if owned < 180:
        failures.append(f"resources 归属只解析到 {owned} 个文件（期望 ≥180），疑似通配模式解析退化")

    # 3. 反向闭包必须包含直接引用方（漏了就假绿）
    rev_map: dict[pathlib.Path, set[pathlib.Path]] = {}
    for proj, refs in graph.items():
        for ref in refs:
            rev_map.setdefault(ref, set()).add(proj)
    if rev_map:
        probe = max(rev_map, key=lambda p: len(rev_map[p]))
        got = reverse_closure(graph, {probe})
        missing = (rev_map[probe] | {probe}) - got
        if missing:
            failures.append(f"反向闭包漏了 {len(missing)} 个直接引用方（探针 {probe}）")

    current, current_global, current_extra = compute_hashes(projects, owners, externals)
    global_now = digest_entries(current_global)
    extra_now = digest_entries(current_extra)

    def run(mutated_projects, mutated_global, mutated_extra=None):
        return resolve(
            projects, graph, current, current_global,
            mutated_projects, mutated_global, unowned,
            current_extra if mutated_extra is None else mutated_extra,
            extra_now,
            current_global,
        )

    # 4. 三者完全一致 → reuse（不编译，直接沿用缓存产物）
    same = run(dict(current), global_now)
    if same["mode"] != "reuse":
        failures.append(f"清单完全一致时判成了 {same['mode']}，应为 reuse（无需编译）")

    # 5. 全局输入变化 → full
    glob_mutated = dict(current_global)
    if glob_mutated:
        key = next(iter(glob_mutated))
        glob_mutated[key] = "deadbeef"
    else:
        glob_mutated["__probe__"] = "deadbeef"
    if run(dict(current), digest_entries(glob_mutated))["mode"] != "full":
        failures.append("全局输入哈希变化未触发全量")

    # 5b. Pack 外被引用工程变化 → full（reuse 的正确性前提之一）
    if current_extra:
        extra_mutated = dict(current_extra)
        key = next(iter(extra_mutated))
        extra_mutated[key] = "deadbeef"
        if run(dict(current), global_now, extra_mutated)["mode"] != "full":
            failures.append("Pack 外被引用工程变化未触发全量（reuse 会假绿）")

    # 6. 无上一版清单 → full
    if resolve(projects, graph, current, current_global, None, "", unowned, current_extra, "", None)["mode"] != "full":
        failures.append("无上一版清单时未触发全量")

    # 7. 代码变化且**存在引用方** → full。引用方在 packed 模式下拿到的是组件包（版本恒
    #    1.0.0，restore 不会重取本阶段刚编出来的程序集），把它塞进同一个编译集只会按旧签名
    #    编译 —— 假红（实测 PR #989 的 CS1061）或假绿（没用到新成员，包里仍是旧 DLL）。
    if rev_map:
        target = max(rev_map, key=lambda p: len(rev_map[p]))
        rel = projects[target]
        mutated = json.loads(json.dumps(current))
        mutated[rel]["c"] = "deadbeef"
        mutated[rel]["h"] = "deadbeef"
        verdict = run(mutated, global_now)
        if verdict["mode"] != "full":
            failures.append(f"有引用方的代码变化未触发全量（{rel}）：引用方只能按旧包编译")
        elif rel not in verdict["affected"]:
            failures.append(f"单项代码变化未计入受影响（{rel}）")
        else:
            callers = {projects[p] for p in rev_map[target] if p in projects}
            leaked = callers & set(verdict["compile_set"])
            if leaked:
                failures.append(f"全量模式下仍把 {len(leaked)} 个引用方留在编译集（探针 {rel}）")

    # 7b. 无引用方的代码变化（叶组件）→ 仍 incremental：只打包自己，没有人在本阶段按旧签名编译
    leaf = next((p for p in sorted(projects) if not rev_map.get(p)), None)
    if leaf is not None:
        rel = projects[leaf]
        mutated = json.loads(json.dumps(current))
        mutated[rel]["c"] = "deadbeef"
        mutated[rel]["h"] = "deadbeef"
        verdict = run(mutated, global_now)
        if verdict["mode"] != "incremental":
            failures.append(f"无引用方的代码变化未判成 incremental（{rel}）")
        elif verdict["compile_set"] != [rel]:
            failures.append(
                f"无引用方的代码变化应只重编 {rel}，实际编译集 {len(verdict['compile_set'])} 个"
            )

    # 8. 纯嵌入资源变化 → incremental，且**不得**把引用方拉进来（这正是本次收紧的收益点）
    embed_only = [r for r, w in owners.items() if w["embed"] and not w["additional"]]
    if embed_only:
        res_rel = embed_only[0]
        target = next(iter(owners[res_rel]["embed"]))
        rel = projects[target]
        mutated = json.loads(json.dumps(current))
        mutated[rel]["e"] = "deadbeef"
        mutated[rel]["h"] = "deadbeef"
        verdict = run(mutated, global_now)
        if verdict["mode"] != "incremental":
            failures.append(f"纯嵌入资源变化未判成 incremental（{res_rel}）")
        elif verdict["compile_set"] != [rel]:
            failures.append(
                f"纯嵌入资源变化应只重编 {rel}，实际编译集 {len(verdict['compile_set'])} 个"
            )

    # 9. AdditionalFiles（生成器输入）变化：可能生成公开成员，引用方同样只能按旧包编译 → 有引用方即全量
    additional_only = [r for r, w in owners.items() if w["additional"]]
    if additional_only and rev_map:
        res_rel = additional_only[0]
        target = next(iter(owners[res_rel]["additional"]))
        rel = projects[target]
        mutated = json.loads(json.dumps(current))
        mutated[rel]["a"] = "deadbeef"
        mutated[rel]["h"] = "deadbeef"
        verdict = run(mutated, global_now)
        if rev_map.get(target) and verdict["mode"] != "full":
            failures.append(f"生成器输入变化且存在引用方时未触发全量（{res_rel}）")

    if failures:
        for f in failures:
            print(f"::error::{f}")
        return 1
    print(
        f"OK — Pack 工程 {len(projects)} 个，引用边 {edges} 条，"
        f"resources 归属 {owned} 个（未归属 {len(unowned)} 个），"
        f"Pack 外被引用工程 {len(externals)} 个，判定自洽"
    )
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify", action="store_true", help="自检：不依赖缓存状态，断言判定逻辑不会漏判")
    parser.add_argument("--write-hashes", action="store_true", help="只刷新当前源码指纹清单，不判定")
    args = parser.parse_args()

    projects = load_pack_projects()
    graph = build_graph(projects)
    owners, unowned = build_resource_ownership(projects)
    externals = discover_external_projects(projects)
    current, current_global, current_extra = compute_hashes(projects, owners, externals)

    if args.verify:
        return verify(projects, graph, owners, unowned, externals)

    if args.write_hashes:
        write_outputs(
            {"mode": "n/a", "reason": "", "affected": [], "affected_kinds": {}, "reverse": [],
             "compile_set": [], "pack_projects": len(projects), "global_changed": [], "unowned_resources": unowned},
            current, current_global, current_extra,
        )
        print(f"已写 {HASHES_PATH}（{len(projects)} 个工程 + 全局输入 + resources 归属 {len(owners)} 个）")
        return 0

    previous_global, previous, previous_extra, previous_global_detail = load_previous_state()
    result = resolve(
        projects, graph, current, current_global, previous, previous_global, unowned,
        current_extra, previous_extra, previous_global_detail,
    )

    # 诊断：清单条目数直接影响判定可信度。少于此数说明缓存里的清单不完整或来自更早的源码状态，
    # 排查「明明只改了一个文件却判出一堆受影响工程」时先看这一行。
    print(f"上一版清单: {len(previous) if previous else 0} 条（当前 {len(current)} 条）")
    print(f"resources 归属: {len(owners)} 个（未归属 {len(unowned)} 个，不进入任何组件包）")
    print(f"Pack 外被引用工程: {len(externals)} 个（变化即全量）")

    # 回退开关（ADR 0187 腿 A）：怀疑判定漏项时设 JCC_FORCE_FULL_PACK=true，
    # 立刻退回今天的行为，不用改代码、不用等一次合并。
    if os.environ.get("JCC_FORCE_FULL_PACK", "").strip().lower() in ("1", "true", "yes"):
        result["mode"] = "full"
        result["reason"] = "JCC_FORCE_FULL_PACK 强制全量"
        result["affected"] = []
        result["affected_kinds"] = {}
        result["reverse"] = []
        result["compile_set"] = []

    write_outputs(result, current, current_global, current_extra)

    print(f"模式: {result['mode']}  —— {result['reason']}")
    print(f"Pack 工程 {result['pack_projects']} 个")
    if result["global_changed"]:
        print(f"变化的全局输入 {len(result['global_changed'])} 个：")
        for name in result["global_changed"][:20]:
            print(f"  {name}")
        if len(result["global_changed"]) > 20:
            print(f"  ... 其余 {len(result['global_changed']) - 20} 个")
    if result["affected"]:
        print(f"受影响工程 {len(result['affected'])} 个：")
        for name in result["affected"][:15]:
            kind = result["affected_kinds"].get(name, "?")
            print(f"  [{kind}] {name}")
        if len(result["affected"]) > 15:
            print(f"  ... 其余 {len(result['affected']) - 15} 个")
    if result["compile_set"]:
        print(f"编译集 {len(result['compile_set'])} 个工程（含反向引用方 {len(result['reverse'])} 个）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
