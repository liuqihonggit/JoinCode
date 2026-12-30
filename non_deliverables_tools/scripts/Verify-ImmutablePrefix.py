#!/usr/bin/env python3
"""不可变前缀门禁 — 禁止运行期改写协议 tools 数组与系统提示前缀（ADR 0267 / TASK391）。

唯一允许的写入口：
  - base.yaml 的 9 个静态基础工具 → AnthropicQueryService.Request.cs 单次赋值
  - 启动期 --append-system-prompt → SystemPromptApplyStep.cs
  - 运行期通知 → AppendRuntimeNoticeAsync（append-only 聊天记录）

用法：
  python non_deliverables_tools/scripts/Verify-ImmutablePrefix.py
"""
from __future__ import annotations

import os
import re
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TIMEOUT_SECONDS = 30

# 已完全消失的旧链路符号（含声明与调用）
FORBIDDEN_SYMBOLS = [
    "FilterDeferredTools",
    "BuildDeferredToolDefinitions",
    "BuildToolSearchToolDefinition",
    "UpdateToolSpecsAsync",
    "SyncDiscoveredToolsFromHistoryAsync",
    "GetDeferredTools",
    "GetDiscoveredTools",
]

# 仅允许启动期调用的系统前缀写入口
DYNAMIC_SYSTEM_CALLS = [
    re.compile(r"\bAddDynamicSystemMessageAsync\s*\("),
    re.compile(r"\bClearDynamicSystemMessagesAsync\s*\("),
]
ALLOWED_DYNAMIC_SYSTEM_FILES = {
    "modules/apps/cli/entry/startup/core/SystemPromptApplyStep.cs",
}

REQUEST_FILE = "modules/llm/core/adapters/llm/query_services/anthropic/AnthropicQueryService.Request.cs"
TOOLS_ASSIGN_RE = re.compile(
    r"\brequest\.Tools\s*(?:\?\?=|\+=|=(?!\s*ToolDiscoveryOrdering\.PutToolSearchFirst\(allTools))"
)
TOOLS_MUTATE_RE = re.compile(r"\brequest\.Tools\s*\?\.")
DECLARATION_RE = re.compile(r"\b(?:Task|void|ValueTask)\s+(?:AddDynamicSystemMessageAsync|ClearDynamicSystemMessagesAsync)\s*\(")


def iter_production_cs():
    modules = ROOT / "modules"
    for path in modules.rglob("*.cs"):
        rel = path.relative_to(ROOT).as_posix()
        parts = path.parts
        if any(p.lower() in ("tests", "obj", "bin", "artifacts") or p.lower().endswith("_tests") for p in parts):
            continue
        yield rel, path


def check() -> int:
    problems: list[str] = []

    for rel, path in iter_production_cs():
        lines = path.read_text(encoding="utf-8-sig", errors="replace").splitlines()
        for lineno, line in enumerate(lines, 1):
            stripped = line.strip()
            if stripped.startswith("//") or stripped.startswith("*"):
                continue
            for sym in FORBIDDEN_SYMBOLS:
                if sym in line:
                    problems.append(f"{rel}:{lineno}: 旧前缀写入链路残留 {sym}")
            if DECLARATION_RE.search(line) or "///" in line:
                continue
            if rel not in ALLOWED_DYNAMIC_SYSTEM_FILES:
                for pattern in DYNAMIC_SYSTEM_CALLS:
                    if pattern.search(line):
                        problems.append(f"{rel}:{lineno}: 运行期系统前缀写入 {pattern.pattern}")
            if rel == REQUEST_FILE:
                if TOOLS_ASSIGN_RE.search(line) or TOOLS_MUTATE_RE.search(line):
                    problems.append(f"{rel}:{lineno}: 非静态 tools 赋值或原地变更")
                if "web_search_tool" in line and not stripped.startswith("///"):
                    problems.append(f"{rel}:{lineno}: 仍从 ExtensionData 注入 web_search_tool")

    if not "const bool hasMcpTools = false;" in (ROOT / REQUEST_FILE).read_text(encoding="utf-8-sig"):
        problems.append(f"{REQUEST_FILE}: hasMcpTools 未按静态基础工具固定为 false")

    notice_iface = (ROOT / "modules/abstractions/abstractions_interfaces/interfaces/chat/IChatContextManager.cs").read_text(encoding="utf-8-sig")
    if "Task AppendRuntimeNoticeAsync(" not in notice_iface:
        problems.append("IChatContextManager 缺少 AppendRuntimeNoticeAsync 运行期通知通道")

    if problems:
        print(f"[FAIL] 不可变前缀门禁失败（{len(problems)} 项）:")
        for item in problems:
            print(f"  - {item}")
        return 1
    print("[OK] 不可变前缀稳定：tools 恒 9 静态基础工具 / 无运行期系统前缀写入 / 通知统一 append-only")
    return 0


def main() -> int:
    with ThreadPoolExecutor(max_workers=1) as pool:
        try:
            return pool.submit(check).result(timeout=TIMEOUT_SECONDS)
        except TimeoutError:
            print(f"[FAIL] 不可变前缀门禁超过 {TIMEOUT_SECONDS}s 上限")
            os._exit(1)


if __name__ == "__main__":
    sys.exit(main())
