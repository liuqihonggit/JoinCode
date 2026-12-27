#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""门禁：modules/** 方向的 ProjectReference 必须带「源码 / 打包组件」条件对。

对应 ADR 0187。缺了这道闸，后人往消费者工程里加一条普通 ProjectReference 不会报错，
但下一次跑 `-p:UsePackedComponents=true` 的 job 就会把整张模块图重编一遍——
退化的信号只有"CI 又变慢了"，没有任何东西会红。

判定依据：build/component-packages.json（真实产出的包清单，由
Convert-ComponentReferences.py --emit-manifest 生成）。不用 `AllowPack=true` 判，
因为声明产包不等于"可当包依赖"（PithosDB.Core 产包但版本 1.3.0，与统一版本属性不符）。

豁免：
  - 目标不在包清单里（Engine / NativeTui.Host / Testing.Common 等确实无包可依赖）
  - 应用入口工程（Exe/WinExe）：测试要 spawn 宿主可执行文件，包里没有 apphost
  - `OutputItemType="Analyzer"`（源生成器必须由源码提供）
  - `ReferenceOutputAssembly="false"`（只要产物，不要程序集）

第二道检查（ADR 0189）：**测试工程无条件引用应用入口工程（Exe/WinExe）只减不增**。
引用入口工程 = 源码编译它 + 它整条依赖链（`native_tui` 227 个 `.cs`、`gh` 75 个……）。E2E 曾因此
每片编 134s × 4 片。存量 12 处（都是「要 spawn 宿主的测试」或「测 Exe 里逻辑的单元测试」）记在
baselines/test-to-app-entry-refs.txt，只允许收紧。
"""

from __future__ import annotations

import json
import pathlib
import re
import sys

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
MANIFEST = REPO_ROOT / "build" / "component-packages.json"
ENTRY_REF_BASELINE = REPO_ROOT / "non_deliverables_tools" / "baselines" / "test-to-app-entry-refs.txt"
SKIP_DIR_PARTS = ("/.xxx/", "/.jcc/", "/artifacts/", "/bin/", "/obj/", "/.nuget/", "/.git/")


def load_components() -> dict[str, str]:
    if not MANIFEST.is_file():
        raise SystemExit(f"缺少 {MANIFEST.relative_to(REPO_ROOT)}，先跑 --emit-manifest")
    payload = json.loads(MANIFEST.read_text(encoding="utf-8"))
    return payload.get("components", {})


def load_entry_ref_baseline() -> set[str]:
    if not ENTRY_REF_BASELINE.is_file():
        return set()
    rows = set()
    for line in ENTRY_REF_BASELINE.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        rows.add(line.replace("\\", "/"))
    return rows


def is_app_entry(csproj: pathlib.Path) -> bool:
    """应用入口工程 = 会产出 apphost 的工程（包里没有 apphost，只能源码编译）。"""
    text = csproj.read_text(encoding="utf-8-sig", errors="replace")
    return re.search(r"<OutputType>\s*(Exe|WinExe)\s*</OutputType>", text, re.IGNORECASE) is not None


def collect_test_to_entry_refs() -> list[str]:
    refs: list[str] = []
    for csproj in REPO_ROOT.rglob("*.csproj"):
        posix = "/" + str(csproj).replace("\\", "/")
        if any(part in posix for part in SKIP_DIR_PARTS):
            continue
        text = csproj.read_text(encoding="utf-8-sig", errors="replace")
        if re.search(r"<ProjectType>\s*test\s*</ProjectType>", text) is None:
            continue
        for match in re.finditer(r"<ProjectReference\b[^>]*/>", text):
            line = match.group(0)
            if "UsePackedComponents" in line:
                continue
            include = re.search(r'Include="([^"]+)"', line)
            if not include:
                continue
            raw = include.group(1)
            if raw.startswith("$(RepoRoot)"):
                rel = raw.replace("$(RepoRoot)", "").replace("\\", "/").lstrip("/")
                target = REPO_ROOT / rel
            else:
                target = (csproj.parent / raw.replace("\\", "/")).resolve()
                try:
                    rel = target.relative_to(REPO_ROOT).as_posix()
                except ValueError:
                    continue
            if not target.is_file() or not is_app_entry(target):
                continue
            refs.append(f"{csproj.relative_to(REPO_ROOT).as_posix()} -> {rel}")
    return refs


def main() -> int:
    components = load_components()
    violations: list[str] = []

    for csproj in REPO_ROOT.rglob("*.csproj"):
        posix = "/" + str(csproj).replace("\\", "/")
        if any(part in posix for part in SKIP_DIR_PARTS):
            continue
        text = csproj.read_text(encoding="utf-8-sig", errors="replace")
        for match in re.finditer(r"<ProjectReference\b[^>]*/>", text):
            line = match.group(0)
            include = re.search(r'Include="([^"]+)"', line)
            if not include or "modules/" not in include.group(1):
                continue
            if "UsePackedComponents" in line:
                continue
            if 'OutputItemType="Analyzer"' in line or 'ReferenceOutputAssembly="false"' in line:
                continue
            if "Aliases=" in line:
                continue  # extern alias 无法由 PackageReference 承载
            rel = include.group(1).replace("$(RepoRoot)", "").replace("\\", "/").lstrip("/")
            if rel not in components:
                continue
            violations.append(
                f"{csproj.relative_to(REPO_ROOT).as_posix()}"
                f"  ->  {rel}（包 {components[rel]}）"
            )

    if violations:
        print(f"::error::发现 {len(violations)} 处无条件的模块引用（ADR 0187）")
        print("这些引用在 UsePackedComponents=true 时会把上游源码整图重编，必须改成条件对：")
        for item in violations:
            print(f"  {item}")
        print("\n修复：python non_deliverables_tools/scripts/Convert-ComponentReferences.py --write")
        return 1

    print(f"检查通过：模块引用的条件化与 {len(components)} 个组件包清单一致。")

    # 第二道：测试 → 应用入口工程的引用只减不增（ADR 0189）
    baseline = load_entry_ref_baseline()
    current = collect_test_to_entry_refs()
    added = [row for row in current if row not in baseline]
    stale = [row for row in sorted(baseline) if row not in current]
    if added or stale:
        if added:
            print(f"::error::新增 {len(added)} 处「测试工程无条件引用应用入口工程」（ADR 0189）")
            print("引用入口工程等于源码编译它和它整条依赖链（native_tui 227 个 .cs、gh 75 个……）：")
            for row in added:
                print(f"  {row}")
            print("修复：真的要用类型就只引持有该类型的库工程；要 spawn 进程就跑 artifact 里的 exe。")
        if stale:
            print(f"::error::基线里有 {len(stale)} 条已不存在，请收紧基线（只减不增）")
            for row in stale:
                print(f"  {row}")
        return 1

    print(f"检查通过：测试 → 应用入口引用保持存量 {len(baseline)} 处（只减不增）。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
