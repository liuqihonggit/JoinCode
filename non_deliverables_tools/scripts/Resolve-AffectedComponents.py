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
   `nuget.config`、`build/**`、`resources/**`、`modules/generators/**`）
2. 单个 Pack 工程目录内文件变化 → 该工程受影响
3. 编译集 = 受影响工程 ∪ **反向闭包（谁引用我）**
   —— packed 模式下正向依赖从 nupkg 解析（ADR 0187 腿 B），不需要重编；
   反向闭包却是正确性要求：A 的公共签名变了而 C 不重编，C 的 DLL 仍按旧 A 编译，
   运行期 MissingMethodException。这是"该重建的漏了"唯一能发作的形态。
4. 没有缓存清单（首次 / 缓存被清）→ 全量
5. 编译集过大 → 全量，省得算半天还更慢

输出：
  artifacts/ci/mode.txt               full | incremental
  artifacts/ci/affected-projects.txt  受影响工程（仓库相对路径）
  artifacts/ci/compile-set.txt        要编译 + 重打包的 Pack 工程（含反向闭包）
  artifacts/ci/compile-set.slnx       同上，给 dotnet build/pack 直接吃
  artifacts/ci/component-hashes.json  当前源码的指纹清单（覆盖写，随缓存保存供下次比对）
  artifacts/ci/affected.json          人类可读的判定明细

用法:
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

# 全局构建输入：变化即全量。这些要么改变构建语义，要么是所有组件的共同输入。
GLOBAL_INPUTS = (
    "Directory.Build.props",
    "Directory.Build.targets",
    "Directory.Packages.props",
    "global.json",
    "nuget.config",
)
GLOBAL_INPUT_DIRS = (
    "build",       # 打包清单、slnx
    "resources",   # 源生成器输入（prompts / composition / orders / dtot…）
    "modules/generators",  # 全局 Analyzer / SourceGenerator，影响任意组件的编译输出
)

# 指纹计算时跳过的路径段（构建产物、归档、VCS）
EXCLUDE_SEGMENTS = {"bin", "obj", ".xxx", ".git", ".vs", "node_modules", "artifacts"}

# 阈值：编译集大到这个程度，全量反而更省
FULL_IF_COMPILE = 107
FULL_IF_AFFECTED = 20

GLOBAL_KEY = "__global__"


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


def hash_files(files) -> str:
    h = hashlib.sha256()
    for f in sorted(files):
        try:
            rel = f.relative_to(REPO_ROOT).as_posix()
        except ValueError:
            rel = f.as_posix()
        h.update(rel.encode("utf-8"))
        h.update(b"\0")
        try:
            h.update(f.read_bytes())
        except OSError:
            h.update(b"<unreadable>")
        h.update(b"\0")
    return h.hexdigest()


def walk_files(root: pathlib.Path):
    if not root.exists():
        return
    for f in root.rglob("*"):
        if f.is_file() and not is_excluded(f.relative_to(REPO_ROOT)):
            yield f


def compute_hashes(projects: dict[pathlib.Path, str]) -> dict[str, str]:
    """{工程相对路径: 指纹} + {"__global__": 全局输入指纹}。"""
    out: dict[str, str] = {}
    for proj, rel in projects.items():
        out[rel] = hash_files(walk_files(proj.parent))
    global_files: list[pathlib.Path] = []
    for name in GLOBAL_INPUTS:
        p = REPO_ROOT / name
        if p.is_file():
            global_files.append(p)
    for name in GLOBAL_INPUT_DIRS:
        global_files.extend(walk_files(REPO_ROOT / name))
    out[GLOBAL_KEY] = hash_files(global_files)
    return out


def load_previous_hashes() -> dict[str, str] | None:
    if not HASHES_PATH.is_file():
        return None
    try:
        data = json.loads(HASHES_PATH.read_text(encoding="utf-8"))
    except (json.JSONDecodeError, OSError):
        return None
    if not isinstance(data, dict) or GLOBAL_KEY not in data:
        return None
    return data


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


def resolve(
    projects: dict[pathlib.Path, str],
    graph: dict[pathlib.Path, list[pathlib.Path]],
    current: dict[str, str],
    previous: dict[str, str] | None,
) -> dict:
    rel_to_proj = {rel: p for p, rel in projects.items()}

    if previous is None:
        affected_rel: list[str] = []
        mode, reason = "full", "没有上一版哈希清单（首次运行 / 缓存被清）"
    elif previous.get(GLOBAL_KEY) != current.get(GLOBAL_KEY):
        affected_rel = []
        mode, reason = "full", "全局构建输入变化（构建语义 / 生成器输入）"
    else:
        changed = sorted(
            rel for rel in projects.values()
            if previous.get(rel) != current.get(rel)
        )
        # 清单里没有的（新增工程）也算受影响
        changed += sorted(rel for rel in projects.values() if rel not in previous)
        affected_rel = sorted(set(changed))
        mode = "incremental"
        if not affected_rel:
            mode, reason = "full", "内容无变化但缓存 key 未命中（可能被 purge），退回全量重打"
        else:
            reason = f"{len(affected_rel)} 个工程内容变化"

    affected = {rel_to_proj[r] for r in affected_rel if r in rel_to_proj}
    rev: set[pathlib.Path] = set()
    compile_set: set[pathlib.Path] = set()

    if mode == "incremental":
        rev = reverse_closure(graph, affected)
        compile_set = affected | rev
        if len(affected) >= FULL_IF_AFFECTED:
            mode, reason = "full", f"受影响工程过多（{len(affected)} 个）：{reason}"
        elif len(compile_set) >= FULL_IF_COMPILE:
            mode, reason = "full", f"编译集接近全量（{len(compile_set)}/{len(projects)} 个工程）"
        else:
            reason = (
                f"{reason}；反向引用方 {len(rev) - len(affected)} 个 "
                f"→ 编译集 {len(compile_set)}/{len(projects)}"
            )
        if mode == "full":
            compile_set = set()

    def rel(p: pathlib.Path) -> str:
        return str(p.relative_to(REPO_ROOT)).replace("\\", "/")

    return {
        "mode": mode,
        "reason": reason,
        "affected": sorted(affected_rel),
        "reverse": sorted(rel(p) for p in rev - affected),
        "compile_set": sorted(rel(p) for p in compile_set),
        "pack_projects": len(projects),
    }


def write_outputs(result: dict, current: dict[str, str]) -> None:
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
    HASHES_PATH.write_text(
        json.dumps(current, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8"
    )


def verify(projects: dict[pathlib.Path, str], graph: dict[pathlib.Path, list[pathlib.Path]]) -> int:
    """门禁：断言判定逻辑不会漏掉该重打包的工程。"""
    failures: list[str] = []

    # 1. 引用图非空 —— slnx 解析退化时这里必须红
    edges = sum(len(v) for v in graph.values())
    if len(projects) < 100:
        failures.append(f"Pack 工程只解析到 {len(projects)} 个，疑似 slnx 解析退化")
    if edges == 0:
        failures.append("引用图为空：csproj 解析失败或所有工程都没有 ProjectReference")

    rev_map: dict[pathlib.Path, set[pathlib.Path]] = {}
    for proj, refs in graph.items():
        for ref in refs:
            rev_map.setdefault(ref, set()).add(proj)

    # 2. 反向闭包必须包含直接引用方（漏了就假绿）
    if rev_map:
        probe = max(rev_map, key=lambda p: len(rev_map[p]))
        got = reverse_closure(graph, {probe})
        missing = (rev_map[probe] | {probe}) - got
        if missing:
            failures.append(f"反向闭包漏了 {len(missing)} 个直接引用方（探针 {probe}）")

    # 3. 用合成清单验证「哈希不同 → 受影响」与「全局输入不同 → 全量」
    current = compute_hashes(projects)
    ok = resolve(projects, graph, current, dict(current))
    if ok["mode"] != "full" or "无变化" not in ok["reason"]:
        # 内容完全一致时应判 full（因为没有可沿用的一致性证明之外的增量空间）
        if ok["mode"] != "full":
            failures.append(f"清单完全一致时判成了 {ok['mode']}，应为 full（无增量依据）")

    if len(projects) > 0:
        one = next(iter(projects.values()))
        mutated = dict(current)
        mutated[one] = "deadbeef"
        verdict = resolve(projects, graph, current, mutated)
        if verdict["mode"] != "incremental" or one not in verdict["affected"]:
            failures.append(f"单项哈希变化未判成受影响（{one}）")

        glob_mutated = dict(current)
        glob_mutated[GLOBAL_KEY] = "deadbeef"
        verdict = resolve(projects, graph, current, glob_mutated)
        if verdict["mode"] != "full":
            failures.append("全局输入哈希变化未触发全量")

        verdict = resolve(projects, graph, current, None)
        if verdict["mode"] != "full":
            failures.append("无上一版清单时未触发全量")

    if failures:
        for f in failures:
            print(f"::error::{f}")
        return 1
    print(f"OK — Pack 工程 {len(projects)} 个，引用边 {edges} 条，判定自洽")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify", action="store_true", help="自检：不依赖缓存状态，断言判定逻辑不会漏判")
    parser.add_argument("--write-hashes", action="store_true", help="只刷新当前源码指纹清单，不判定")
    args = parser.parse_args()

    projects = load_pack_projects()
    graph = build_graph(projects)
    current = compute_hashes(projects)

    if args.verify:
        return verify(projects, graph)

    if args.write_hashes:
        OUT_DIR.mkdir(parents=True, exist_ok=True)
        HASHES_PATH.write_text(
            json.dumps(current, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8"
        )
        print(f"已写 {HASHES_PATH}（{len(projects)} 个工程 + 全局输入）")
        return 0

    previous = load_previous_hashes()
    result = resolve(projects, graph, current, previous)

    # 诊断：清单条目数直接影响判定可信度。少于此数说明缓存里的清单不完整或来自更早的源码状态，
    # 排查「明明只改了一个文件却判出一堆受影响工程」时先看这一行。
    print(f"上一版清单: {len(previous) if previous else 0} 条（当前 {len(current)} 条）")

    # 回退开关（ADR 0187 腿 A）：怀疑判定漏项时设 JCC_FORCE_FULL_PACK=true，
    # 立刻退回今天的行为，不用改代码、不用等一次合并。
    if os.environ.get("JCC_FORCE_FULL_PACK", "").strip().lower() in ("1", "true", "yes"):
        result["mode"] = "full"
        result["reason"] = "JCC_FORCE_FULL_PACK 强制全量"
        result["affected"] = []
        result["reverse"] = []
        result["compile_set"] = []

    write_outputs(result, current)

    print(f"模式: {result['mode']}  —— {result['reason']}")
    print(f"Pack 工程 {result['pack_projects']} 个")
    if result["affected"]:
        print(f"受影响工程 {len(result['affected'])} 个：")
        for name in result["affected"][:15]:
            print(f"  {name}")
        if len(result["affected"]) > 15:
            print(f"  ... 其余 {len(result['affected']) - 15} 个")
    if result["compile_set"]:
        print(f"编译集 {len(result['compile_set'])} 个工程（含反向引用方 {len(result['reverse'])} 个）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
