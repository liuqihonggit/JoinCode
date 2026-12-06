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
"""

from __future__ import annotations

import json
import pathlib
import re
import sys

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
MANIFEST = REPO_ROOT / "build" / "component-packages.json"
SKIP_DIR_PARTS = ("/.xxx/", "/artifacts/", "/bin/", "/obj/", "/.nuget/", "/.git/")


def load_components() -> dict[str, str]:
    if not MANIFEST.is_file():
        raise SystemExit(f"缺少 {MANIFEST.relative_to(REPO_ROOT)}，先跑 --emit-manifest")
    payload = json.loads(MANIFEST.read_text(encoding="utf-8"))
    return payload.get("components", {})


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
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
