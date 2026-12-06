#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 modules/** 方向的 ProjectReference 机械改写成「源码 / 打包组件」条件对。

背景（ADR 0187）：`UsePackedComponents=true` 时下游应只依赖 NuGet 包，不编上游源码。
仓库里模块层已大量手写条件对，但消费者工程（CLI / Engine / 测试工程）仍有无条件引用，
于是一个测试 job 会把整张模块图重编一遍（实测 65~112 个项目、130s）。

本脚本只做一件事：对「目标工程确实有对应 nupkg」的引用，就地展开成

    <ProjectReference Condition="'$(UsePackedComponents)' != 'true'" Include="..." .../>
    <PackageReference   Condition="'$(UsePackedComponents)' == 'true'"  Include="包名" Version="$(JccComponentPackageVersion)" />

改写是幂等的：已带 `UsePackedComponents` 条件的引用会被跳过。

不可改写的引用（脚本会打印原因，供人工决策）：
  - 目标工程不产出 nupkg（如 jcc / JoinCode.Engine / Testing.Common）
  - `OutputItemType="Analyzer"`（源生成器必须由源码提供）
  - `ReferenceOutputAssembly="false"`（只要产物，不要程序集）
  - `<IsPackable>false</IsPackable>` 显式禁止打包

用法:
  python non_deliverables_tools/scripts/Convert-ComponentReferences.py --dry-run
  python non_deliverables_tools/scripts/Convert-ComponentReferences.py --write --scope tests
"""

from __future__ import annotations

import argparse
import pathlib
import re
import sys
import zipfile
from typing import Iterable

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
NUPKG_DIR = REPO_ROOT / "artifacts" / "nuget"

SKIP_DIR_PARTS = ("/.xxx/", "/artifacts/", "/bin/", "/obj/", "/.nuget/", "/.git/")

VERSION_PROPERTY = "$(JccComponentPackageVersion)"
JCC_VERSION = "1.0.0"  # 与 Directory.Build.props 的 JccComponentPackageVersion 一致


def load_packages() -> dict[str, str]:
    """从已产出的 nupkg 里读「包名 → 版本」。

    不能靠文件名剥版本号：组件版本并不统一（PithosDB.Core 是 1.3.0，其余 1.0.0），
    硬编码 `1.0.0` 会把 1.3.0 的包误判成不存在。包名与版本都以 nuspec 为准。
    """
    if not NUPKG_DIR.is_dir():
        raise SystemExit(f"找不到 {NUPKG_DIR}，先跑一次全量 pack 才能确定包名")
    packages: dict[str, str] = {}
    for nupkg in NUPKG_DIR.glob("*.nupkg"):
        with zipfile.ZipFile(nupkg) as archive:
            nuspec = next((n for n in archive.namelist() if n.endswith(".nuspec")), None)
            if nuspec is None:
                continue
            xml = archive.read(nuspec).decode("utf-8", "replace")
        id_match = re.search(r"<id>([^<]+)</id>", xml)
        version_match = re.search(r"<version>([^<]+)</version>", xml)
        if id_match:
            packages[id_match.group(1).strip()] = (
                version_match.group(1).strip() if version_match else JCC_VERSION
            )
    return packages



def read_props(csproj: pathlib.Path) -> dict[str, str | None]:
    text = csproj.read_text(encoding="utf-8-sig", errors="replace")
    out: dict[str, str | None] = {}
    for key in ("PackageId", "AssemblyName", "IsPackable", "OutputType"):
        match = re.search(rf"<{key}>([^<]+)</{key}>", text)
        out[key] = match.group(1).strip() if match else None
    return out


def resolve_package_id(csproj: pathlib.Path, packages: dict[str, str]) -> tuple[str | None, str]:
    """按候选集反查包名，只在唯一命中时返回；同时给出不可改写的原因。

    仓库里包名不由单一规则决定：多数组件是 `JoinCode.<项目名>`，但 Structura 显式
    声明 AssemblyName=Structura、包名却是 JoinCode.Structura；Hub 声明 PackageId=JoinCode.Hub。
    所以这里以「实际产出的 nupkg 名单」为准，用候选集反查，避免猜错包名把 CI 编红。

    应用入口工程（Exe/WinExe）即使产包也不改写：测试要的是能 spawn 的宿主可执行文件，
    包里的 `lib/<tfm>/*.dll` 不含 apphost，改包引用只会在运行期炸（ADR 0187 教训）。
    """
    props = read_props(csproj)
    if props.get("IsPackable") == "false":
        return None, "目标工程 IsPackable=false（不产出 nupkg）"
    if (props.get("OutputType") or "").lower() in ("exe", "winexe"):
        return None, "应用入口工程（Exe/WinExe）：需源码产出可执行文件"
    candidates = [
        props.get("PackageId"),
        props.get("AssemblyName"),
        f"JoinCode.{csproj.stem}",
        csproj.stem,
    ]
    hits = [c for c in candidates if c and c in packages]
    if len(set(hits)) != 1:
        return None, "目标工程不产出 nupkg（无法用包替代）"
    package_id = hits[0]
    if packages[package_id] != JCC_VERSION:
        return None, f"包版本 {packages[package_id]} 与 {VERSION_PROPERTY} 不一致"
    return package_id, ""


def iter_csproj() -> Iterable[pathlib.Path]:
    for path in REPO_ROOT.rglob("*.csproj"):
        posix = "/" + str(path).replace("\\", "/")
        if any(part in posix for part in SKIP_DIR_PARTS):
            continue
        yield path


def classify_scope(csproj: pathlib.Path) -> str:
    posix = "/" + str(csproj).replace("\\", "/")
    if "/test/" in posix or "/tests/" in posix or csproj.stem.endswith((".Tests", ".Test")):
        return "tests"
    if "/non_deliverables_tools/" in posix:
        return "tools"
    return "modules"


def build_edits(
    scope: str | None,
    packages: dict[str, str],
) -> tuple[list[tuple[pathlib.Path, str, str]], list[tuple[pathlib.Path, str, str]]]:
    """返回 (可改写, 不可改写)。每条记录 = (文件, 目标项目名, 原因或包名)。"""
    convertible: list[tuple[pathlib.Path, str, str]] = []
    blocked: list[tuple[pathlib.Path, str, str]] = []

    for csproj in iter_csproj():
        if scope and classify_scope(csproj) != scope:
            continue
        text = csproj.read_text(encoding="utf-8-sig", errors="replace")
        for match in re.finditer(r"<ProjectReference\b[^>]*/>", text):
            line = match.group(0)
            include = re.search(r'Include="([^"]+)"', line)
            if not include or "modules/" not in include.group(1):
                continue
            if "UsePackedComponents" in line:
                continue
            target_name = include.group(1).replace("\\", "/").rsplit("/", 1)[-1]
            if 'OutputItemType="Analyzer"' in line:
                blocked.append((csproj, target_name, "源生成器（Analyzer）"))
                continue
            if 'Aliases=' in line:
                blocked.append((csproj, target_name, "带 Aliases 外部别名（PackageReference 无法承载）"))
                continue
            if 'ReferenceOutputAssembly="false"' in line:
                blocked.append((csproj, target_name, "只要产物（ReferenceOutputAssembly=false）"))
                continue
            rel = include.group(1).replace("$(RepoRoot)", "").replace("\\", "/")
            target = (REPO_ROOT / rel.lstrip("/")).resolve()
            if not target.is_file():
                blocked.append((csproj, target_name, f"目标不存在: {rel}"))
                continue
            package_id, reason = resolve_package_id(target, packages)
            if package_id is None:
                blocked.append((csproj, target_name, reason))
                continue
            convertible.append((csproj, target_name, package_id))

    return convertible, blocked


def rewrite(csproj: pathlib.Path, packages: dict[str, str]) -> int:
    """就地改写单个文件，返回改写条数。"""
    text = csproj.read_text(encoding="utf-8-sig", errors="replace")
    changed = 0

    def replace(match: re.Match[str]) -> str:
        nonlocal changed
        line = match.group(0)
        include = re.search(r'Include="([^"]+)"', line)
        if not include or "modules/" not in include.group(1) or "UsePackedComponents" in line:
            return line
        if 'OutputItemType="Analyzer"' in line or 'ReferenceOutputAssembly="false"' in line:
            return line
        if 'Aliases=' in line:
            return line
        rel = include.group(1).replace("$(RepoRoot)", "").replace("\\", "/")
        target = (REPO_ROOT / rel.lstrip("/")).resolve()
        if not target.is_file():
            return line
        package_id, _ = resolve_package_id(target, packages)
        if package_id is None:
            return line

        indent = line[: len(line) - len(line.lstrip())]
        extra = re.sub(r'\s*Include="[^"]+"', "", line)
        extra = extra[len("<ProjectReference"): -len("/>")].rstrip()
        source_line = (
            f'{indent}<ProjectReference Condition="\'$(UsePackedComponents)\' != \'true\'"'
            f' Include="{include.group(1)}"{extra} />'
        )
        package_line = (
            f'{indent}<PackageReference Condition="\'$(UsePackedComponents)\' == \'true\'"'
            f' Include="{package_id}" Version="{VERSION_PROPERTY}" />'
        )
        changed += 1
        return f"{source_line}\n{package_line}"

    new_text = re.sub(r"<ProjectReference\b[^>]*/>", replace, text)
    if changed:
        csproj.write_text(new_text, encoding="utf-8")
    return changed


MANIFEST_PATH = REPO_ROOT / "build" / "component-packages.json"


def emit_manifest(packages: dict[str, str]) -> int:
    """把「工程路径 → 包名」固化成声明文件，供门禁与后续脚本共用。

    以真实产出的 nupkg 名单为准，不猜规则：`AllowPack=true` 并不等于产包
    （PithosDB.Core 就是反例），包名也不统一（Structura → JoinCode.Structura）。
    """
    mapping: dict[str, str] = {}
    for csproj in iter_csproj():
        package_id, _ = resolve_package_id(csproj, packages)
        if package_id is None:
            continue
        rel = csproj.relative_to(REPO_ROOT).as_posix()
        mapping[rel] = package_id

    import json

    MANIFEST_PATH.parent.mkdir(parents=True, exist_ok=True)
    payload = {
        "_comment": "由 Convert-ComponentReferences.py --emit-manifest 生成；不要手改。",
        "version_property": VERSION_PROPERTY,
        "components": dict(sorted(mapping.items())),
    }
    MANIFEST_PATH.write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(f"已写出 {MANIFEST_PATH.relative_to(REPO_ROOT)}：{len(mapping)} 个组件")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--scope", choices=["tests", "modules", "tools"], default=None,
                        help="只处理某一类工程；默认全仓")
    parser.add_argument("--write", action="store_true", help="真正写入（默认只 dry-run）")
    parser.add_argument("--files", nargs="*", default=None, help="只处理指定文件（相对仓库根）")
    parser.add_argument("--emit-manifest", action="store_true",
                        help="只生成 build/component-packages.json")
    args = parser.parse_args()

    packages = load_packages()
    if args.emit_manifest:
        return emit_manifest(packages)
    convertible, blocked = build_edits(args.scope, packages)

    if args.files:
        wanted = {pathlib.Path(f).as_posix().lstrip("./") for f in args.files}
        convertible = [(f, t, p) for f, t, p in convertible
                       if f.relative_to(REPO_ROOT).as_posix() in wanted]
        blocked = [(f, t, r) for f, t, r in blocked
                   if f.relative_to(REPO_ROOT).as_posix() in wanted]

    files: dict[str, int] = {}
    for csproj, _, _ in convertible:
        key = csproj.relative_to(REPO_ROOT).as_posix()
        files[key] = files.get(key, 0) + 1

    print(f"可改写引用: {len(convertible)} 处，涉及 {len(files)} 个文件")
    for name, count in sorted(files.items(), key=lambda kv: -kv[1])[:25]:
        print(f"  {count:3d}  {name}")
    if len(files) > 25:
        print(f"  ... 其余 {len(files) - 25} 个文件")

    print(f"\n不可改写: {len(blocked)} 处")
    reasons: dict[str, int] = {}
    for _, _, reason in blocked:
        reasons[reason] = reasons.get(reason, 0) + 1
    for reason, count in sorted(reasons.items(), key=lambda kv: -kv[1]):
        print(f"  {count:3d}  {reason}")

    if not args.write:
        print("\n[dry-run] 未写入任何文件。加 --write 落地。")
        return 0

    total = 0
    for csproj in {f for f, _, _ in convertible}:
        total += rewrite(csproj, packages)
    print(f"\n已写入 {total} 处引用，共 {len({f for f, _, _ in convertible})} 个文件。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
