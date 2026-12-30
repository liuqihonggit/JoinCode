#!/usr/bin/env python3
"""ToolCore 纯核边界门禁 — 纯核零 DI/IO/会话，宿主与分组 exe 共用单一实现（TASK392）。

判定：
  1. modules/tools/tool_core/**/*.csproj 不引用 PackageReference；ProjectReference 只允许指向其它 ToolCore.*
  2. modules/tools/tool_core/**/*.cs 不含宿主/IO/会话依赖
  3. file 组消费点（Hands.Core / jcc-tool-file）均引用 ToolCore.File.csproj，
     且不再自持 SplitLines / ReplaceFirst / CountOccurrences / ParsePatch 等私有算法，
     统一调用 FileTextCore / PatchCore

用法：
  python non_deliverables_tools/scripts/Verify-ToolCoreBoundary.py
"""
from __future__ import annotations

import os
import re
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TIMEOUT_SECONDS = 30
CORE_DIR = ROOT / "modules" / "tools" / "tool_core"

FORBIDDEN_CODE = [
    "Console.",
    "System.IO.File",
    "ILogger",
    "IServiceProvider",
    "ISession",
    "MessageBox",
    "Environment.",
    "ToolDiagnostic",
    "L.T(",
]

CONSUMERS = [
    ROOT / "modules/cognition/hands_core/Hands.Core.csproj",
    ROOT / "modules/tools/cli_nodes/groups/file/jcc_tool_file.csproj",
]
CONSUMER_CODE = [
    ROOT / "modules/cognition/hands_core/tool_handlers/core/logic/FileEditLogic.cs",
    ROOT / "modules/tools/cli_nodes/groups/file/private/FileCommands.cs",
    ROOT / "modules/cognition/hands_core/tool_handlers/core/logic/ApplyPatchLogic.cs",
    ROOT / "modules/cognition/hands_core/tool_handlers/dev_tools/handlers/FileToolHandlers.Patch.cs",
    ROOT / "modules/tools/cli_nodes/groups/file/private/FilePatchCommands.cs",
]
LOCAL_ALGORITHMS = [
    r"private static .*\bSplitLines\(",
    r"private static .*\bReplaceFirst\(",
    r"private static .*\bCountOccurrences\(",
    r"private static .*\bParsePatch\(",
    r"private static .*\bVerifyContext\(",
    r"private static .*\bApplyHunk\(",
    r"private static .*\bBuildContextMismatchMessage\(",
    r"private static .*\bExtractPatchTargetPaths\(",
    r"private static .*\bResolvePath\(",
]
PATCH_CONSUMERS = [
    ROOT / "modules/cognition/hands_core/tool_handlers/core/logic/ApplyPatchLogic.cs",
    ROOT / "modules/cognition/hands_core/tool_handlers/dev_tools/handlers/FileToolHandlers.Patch.cs",
    ROOT / "modules/tools/cli_nodes/groups/file/private/FilePatchCommands.cs",
]


def check() -> int:
    problems: list[str] = []

    for csproj in sorted(CORE_DIR.rglob("*.csproj")):
        text = csproj.read_text(encoding="utf-8")
        if "<PackageReference" in text:
            problems.append(f"{csproj.relative_to(ROOT)}: 纯核不得引用外部包")
        for ref in re.findall(r'<ProjectReference\s+Include="([^"]+)"', text):
            if "tool_core" not in ref.replace("\\", "/").lower():
                problems.append(f"{csproj.relative_to(ROOT)}: 纯核只允许引用其它 ToolCore 项目，实际 {ref}")

    for cs in sorted(CORE_DIR.rglob("*.cs")):
        text = cs.read_text(encoding="utf-8")
        for token in FORBIDDEN_CODE:
            if token in text:
                problems.append(f"{cs.relative_to(ROOT)}: 纯核出现禁止依赖 {token}")

    for csproj in CONSUMERS:
        text = csproj.read_text(encoding="utf-8")
        if "ToolCore.File.csproj" not in text:
            problems.append(f"{csproj.relative_to(ROOT)}: 未引用 ToolCore.File.csproj")

    for cs in CONSUMER_CODE:
        text = cs.read_text(encoding="utf-8")
        for pattern in LOCAL_ALGORITHMS:
            if re.search(pattern, text):
                problems.append(f"{cs.relative_to(ROOT)}: 仍自持重复算法 {pattern}")

    for cs in PATCH_CONSUMERS:
        text = cs.read_text(encoding="utf-8")
        if "PatchCore." not in text:
            problems.append(f"{cs.relative_to(ROOT)}: 未消费 PatchCore 单一算法源")

    if problems:
        print("[FAIL] ToolCore 纯核边界门禁未通过")
        for item in problems:
            print(f"  - {item}")
        return 1
    print("[OK] ToolCore 纯核边界门禁通过")
    return 0


def main() -> int:
    with ThreadPoolExecutor(max_workers=1) as pool:
        try:
            return pool.submit(check).result(timeout=TIMEOUT_SECONDS)
        except TimeoutError:
            print(f"[FAIL] ToolCore 纯核边界门禁超过 {TIMEOUT_SECONDS}s 上限")
            os._exit(1)


if __name__ == "__main__":
    sys.exit(main())
