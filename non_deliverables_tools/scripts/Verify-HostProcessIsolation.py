#!/usr/bin/env python3
"""宿主 ↔ 分组进程隔离门禁 — 宿主不引用 process 实现，分组 exe 不反向依赖宿主（ADR 0267 / TASK392 P3）。

判定：
  1. 宿主生产项目（cognition / mcp / perception / llm，排除测试）ProjectReference 不得指向
     cli_nodes/groups、legacy_process_tool_handlers、jcc_tool_*
  2. 13 个分组 exe（jcc_tool_*.csproj）ProjectReference 不得指向宿主生产项目
  3. 生成器保留 FilterHostRegistryHandlers 双保险，且 tool_exposure.yaml / base.yaml 存在

用法：
  python non_deliverables_tools/scripts/Verify-HostProcessIsolation.py
"""
from __future__ import annotations

import os
import re
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TIMEOUT_SECONDS = 30
HOST_ROOTS = [
    ROOT / "modules" / "cognition",
    ROOT / "modules" / "mcp",
    ROOT / "modules" / "perception",
    ROOT / "modules" / "llm",
]
PROCESS_MARKERS = ("cli_nodes/groups", "legacy_process_tool_handlers", "jcc_tool_")
HOST_MARKERS = ("modules/cognition", "modules/mcp/", "modules/perception", "modules/llm")
REF_PATTERN = re.compile(r'<ProjectReference\s+Include="([^"]+)"')


def is_host_project(path: Path) -> bool:
    return "tests" not in path.as_posix().lower()


def check() -> int:
    problems: list[str] = []
    host_count = 0
    node_count = 0

    for directory in HOST_ROOTS:
        for csproj in sorted(directory.rglob("*.csproj")):
            if not is_host_project(csproj):
                continue
            host_count += 1
            text = csproj.read_text(encoding="utf-8")
            for ref in REF_PATTERN.findall(text):
                normalized = ref.replace("\\", "/").lower()
                if any(marker in normalized for marker in PROCESS_MARKERS):
                    problems.append(f"{csproj.relative_to(ROOT)}: 宿主引用分组进程实现 {ref}")

    for csproj in sorted((ROOT / "modules" / "tools" / "cli_nodes" / "groups").rglob("jcc_tool_*.csproj")):
        node_count += 1
        text = csproj.read_text(encoding="utf-8")
        for ref in REF_PATTERN.findall(text):
            normalized = ref.replace("\\", "/").lower()
            if any(marker in normalized for marker in HOST_MARKERS):
                problems.append(f"{csproj.relative_to(ROOT)}: 分组 exe 反向依赖宿主 {ref}")

    generator = ROOT / "modules/generators/mcp_tool_dispatch_generator/McpToolDispatchGenerator.cs"
    if "FilterHostRegistryHandlers" not in generator.read_text(encoding="utf-8"):
        problems.append("McpToolDispatchGenerator.cs: 缺少 FilterHostRegistryHandlers 暴露层双保险")
    for config in (ROOT / "resources/tools/tool_exposure.yaml", ROOT / "resources/tools/base.yaml"):
        if not config.is_file():
            problems.append(f"{config.relative_to(ROOT)}: 放置配置缺失")

    if problems:
        print("[FAIL] 宿主 ↔ 分组进程隔离门禁未通过")
        for item in problems:
            print(f"  - {item}")
        return 1
    print(f"[OK] 宿主 ↔ 分组进程隔离通过：{host_count} 宿主生产项目 / {node_count} 分组 exe 双向零跨界引用，暴露层双保险在位")
    return 0


def main() -> int:
    with ThreadPoolExecutor(max_workers=1) as pool:
        try:
            return pool.submit(check).result(timeout=TIMEOUT_SECONDS)
        except TimeoutError:
            print(f"[FAIL] 宿主 ↔ 分组进程隔离门禁超过 {TIMEOUT_SECONDS}s 上限")
            os._exit(1)


if __name__ == "__main__":
    sys.exit(main())
