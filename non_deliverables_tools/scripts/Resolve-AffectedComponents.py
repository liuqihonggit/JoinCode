#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把「本次 PR 改了哪些文件」解析成「哪些组件需要重编 + 重打包」。

背景（ADR 0187 腿 A）：`build` job 为了产出组件包，会把 Pack.slnx 的 147 个工程全量编一遍
（实测 99s）、再把 129 个组件全量打包（16s）。可是一次普通改动的 PR 往往只碰 1~3 个模块，
其余 120+ 个组件与上次逐字节相同 —— 它们不需要重编，直接沿用缓存里的 nupkg 即可。

判定原则（宁可全量，不要假绿）：

1. 全局构建属性/清单变化 → 全量（`Directory.Build.*`、`global.json`、`nuget.config`、`build/**`）
2. 改动文件落在某个 Pack 工程目录内 → 该工程受影响
3. 改动文件在 `modules/` 下却不属于任何 Pack 工程目录（共享源码目录等）→ 全量
4. 受影响集合过大（重编闭包接近全量）→ 直接全量，省得算半天还更慢
5. 其它（docs / test 非成员 / .github / 脚本）→ 忽略

输出：
  artifacts/ci/mode.txt             full | incremental
  artifacts/ci/affected-projects.txt  每行一个仓库相对路径（受影响工程，非闭包）
  artifacts/ci/affected.json        人类可读的判定明细

用法:
  python non_deliverables_tools/scripts/Resolve-AffectedComponents.py --base <sha> --head <sha>
  python non_deliverables_tools/scripts/Resolve-AffectedComponents.py --changed-files list.txt
"""

from __future__ import annotations

import argparse
import json
import pathlib
import re
import subprocess
import sys

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT_DIR = REPO_ROOT / "artifacts" / "ci"
PACK_SLNX = REPO_ROOT / "build" / "sln" / "JoinCode.Pack.slnx"

# 一旦变化就必须全量重建的文件/目录（构建语义或组件清单本身变了）
GLOBAL_PATTERNS = (
    re.compile(r"^Directory\.Build\.(props|targets)$"),
    re.compile(r"^Directory\.Packages\.props$"),
    re.compile(r"^global\.json$"),
    re.compile(r"^nuget\.config$"),
    re.compile(r"^build/.*$"),
)

# 与组件产物无关的路径（改了也不必重打组件包）
IGNORED_PREFIXES = (
    "docs/",
    ".github/",
    ".workbuddy/",
    ".xxx/",
    "artifacts/",
    "scripts/",
    "native_gui/",
)

# 共享源码目录：在 modules/ 下但不属于任何工程目录 → 无法可靠判定归属，按全量处理
SHARED_SOURCE_ROOTS = ("modules/", "native_tui/")

# 阈值：闭包大到这个程度，全量反而更省
FULL_IF_CLOSURE = 107
FULL_IF_AFFECTED = 20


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


def parse_project_refs(proj: pathlib.Path) -> list[pathlib.Path]:
    """解析一个 csproj 的 ProjectReference（含条件引用：源码构建它们都会参与）。"""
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


def compute_closure(affected: set[pathlib.Path]) -> set[pathlib.Path]:
    """受影响工程的源码依赖闭包（这些工程都要被编译出来才能打包/出 exe）。"""
    seen: set[pathlib.Path] = set()
    stack = list(affected)
    while stack:
        cur = stack.pop()
        if cur in seen or not cur.is_file():
            continue
        seen.add(cur)
        for ref in parse_project_refs(cur):
            if ref not in seen:
                stack.append(ref)
    return seen


def git_changed_files(base: str, head: str) -> list[str]:
    proc = subprocess.run(
        ["git", "diff", "--name-only", base, head],
        cwd=REPO_ROOT, capture_output=True, text=True, check=False,
    )
    if proc.returncode != 0:
        raise SystemExit(f"git diff 失败: {proc.stderr.strip()}")
    return [line.strip() for line in proc.stdout.splitlines() if line.strip()]


def resolve(changed: list[str], projects: dict[pathlib.Path, str]) -> dict:
    # 工程目录 → 工程（长目录优先，处理工程嵌套）
    dir_to_proj = sorted(
        ((p.parent, p) for p in projects), key=lambda kv: len(str(kv[0])), reverse=True
    )

    affected: set[pathlib.Path] = set()
    ignored: list[str] = []
    full_reasons: list[str] = []

    for rel in changed:
        posix = rel.replace("\\", "/")
        if any(pat.match(posix) for pat in GLOBAL_PATTERNS):
            full_reasons.append(f"全局构建文件: {posix}")
            continue
        if any(posix.startswith(pre) for pre in IGNORED_PREFIXES):
            ignored.append(posix)
            continue

        file_path = (REPO_ROOT / posix).resolve()
        owner = None
        for proj_dir, proj in dir_to_proj:
            try:
                file_path.relative_to(proj_dir)
            except ValueError:
                continue
            owner = proj
            break

        if owner is not None:
            affected.add(owner)
            continue

        if any(posix.startswith(root) for root in SHARED_SOURCE_ROOTS):
            full_reasons.append(f"modules/ 下不属于任何 Pack 工程的共享源码: {posix}")
            continue
        ignored.append(posix)

    mode = "incremental"
    reason = ""
    closure: set[pathlib.Path] = set()

    if full_reasons:
        mode, reason = "full", full_reasons[0]
    elif not affected:
        mode, reason = "full", "无可归属的受影响工程（改动未命中任何组件）"
    else:
        closure = compute_closure(affected)
        if len(affected) >= FULL_IF_AFFECTED:
            mode, reason = "full", f"受影响工程过多（{len(affected)} 个）"
        elif len(closure) >= FULL_IF_CLOSURE:
            mode, reason = "full", f"重编闭包接近全量（{len(closure)} 个工程）"
        else:
            reason = f"仅 {len(affected)} 个工程受影响，闭包 {len(closure)} 个"

    return {
        "mode": mode,
        "reason": reason,
        "changed_files": len(changed),
        "ignored": ignored[:20],
        "affected": sorted(projects[p] for p in affected if p in projects),
        "closure": sorted(str(p.relative_to(REPO_ROOT)).replace("\\", "/") for p in closure if p.is_file()),
        "full_reasons": full_reasons,
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", default=None, help="基线 commit（PR 的 base sha）")
    parser.add_argument("--head", default=None, help="目标 commit（PR 的 head sha）")
    parser.add_argument("--changed-files", default=None, help="改用一个文件列表文件代替 git diff")
    args = parser.parse_args()

    if args.changed_files:
        changed = [ln.strip() for ln in pathlib.Path(args.changed_files).read_text(encoding="utf-8").splitlines() if ln.strip()]
    elif args.base and args.head:
        changed = git_changed_files(args.base, args.head)
    else:
        raise SystemExit("需要 --base/--head 或 --changed-files")

    projects = load_pack_projects()
    result = resolve(changed, projects)

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    (OUT_DIR / "mode.txt").write_text(result["mode"] + "\n", encoding="utf-8")
    (OUT_DIR / "affected-projects.txt").write_text(
        "\n".join(result["affected"]) + ("\n" if result["affected"] else ""), encoding="utf-8"
    )
    (OUT_DIR / "affected.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )

    print(f"模式: {result['mode']}  —— {result['reason']}")
    print(f"改动 {result['changed_files']} 个文件；Pack 工程 {len(projects)} 个")
    if result["affected"]:
        print(f"受影响工程 {len(result['affected'])} 个：")
        for name in result["affected"][:15]:
            print(f"  {name}")
        if len(result["affected"]) > 15:
            print(f"  ... 其余 {len(result['affected']) - 15} 个")
    if result["closure"]:
        print(f"重编闭包 {len(result['closure'])} 个工程")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
