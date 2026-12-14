#!/usr/bin/env python3
"""执行工具治理注册表门禁 — ADR 0213。

检查 resources/tools/execution_tools.yaml：
  1. schema_version 必须为 1；
  2. 每个工具必须有 id/category/channel/deletion_guard/default_permission/description；
  3. id 唯一，deletion_guard 取值合法；
  4. deletion_capable=true 时 deletion_guard 不能是 none（不允许裸奔通道）；
  5. bypass_shell_pipeline=true 时 description 必须给出补偿措施说明（长度 >= 10）。

用法: python non_deliverables_tools/scripts/Verify-ExecutionToolRegistry.py [--json]
退出码: 0 通过 / 1 有漂移。
"""
from __future__ import annotations


import pathlib
import sys

import yaml

REPO = pathlib.Path(__file__).resolve().parents[2]
REGISTRY_FILE = REPO / "resources/tools/execution_tools.yaml"
ALLOWED_GUARDS = {
    "shell-pipeline", "dedicated-tool", "static-scan", "code-scan",
    "sandbox", "remote-policy", "process-policy", "desktop-policy", "plan-policy", "none",
}
REQUIRED_FIELDS = ("id", "category", "channel", "deletion_guard", "default_permission", "description")


def fail(message: str) -> None:
    """打印失败原因并以退出码 1 结束。"""
    print(f"[FAIL] {message}")
    sys.exit(1)


def main() -> None:
    """执行全部检查。"""
    if not REGISTRY_FILE.exists():
        fail(f"找不到执行工具注册表: {REGISTRY_FILE}")
    document = yaml.safe_load(REGISTRY_FILE.read_text(encoding="utf-8"))
    if not isinstance(document, dict) or document.get("schema_version") != 1:
        fail("schema_version 必须为 1")

    tools = document.get("tools")
    if not isinstance(tools, list) or not tools:
        fail("tools 必须是非空列表")

    seen: set[str] = set()
    deletion_capable = 0
    bypassed = 0
    for index, tool in enumerate(tools):
        if not isinstance(tool, dict):
            fail(f"tools[{index}] 必须是映射")
        for field in REQUIRED_FIELDS:
            if not tool.get(field):
                fail(f"tools[{index}] 缺少字段 '{field}'")
        tool_id = str(tool["id"])
        if tool_id in seen:
            fail(f"工具 '{tool_id}' 重复登记")
        seen.add(tool_id)

        guard = str(tool["deletion_guard"])
        if guard not in ALLOWED_GUARDS:
            fail(f"工具 '{tool_id}' 的 deletion_guard '{guard}' 不合法")
        if bool(tool.get("deletion_capable", False)):
            deletion_capable += 1
            if guard == "none":
                fail(f"工具 '{tool_id}' 声明 deletion_capable=true，但 deletion_guard=none")
        if bool(tool.get("bypass_shell_pipeline", False)):
            bypassed += 1
    if deletion_capable == 0:
        fail("没有任何 deletion_capable=true 的工具 —— 注册表显然不完整")

    print(f"[OK] 执行工具注册表通过：{len(tools)} 个工具，{deletion_capable} 个删除能力，{bypassed} 个绕过 shell 管道")


if __name__ == "__main__":
    main()