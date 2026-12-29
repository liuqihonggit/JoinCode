#!/usr/bin/env python3
"""DSG084 接线门禁 — AI 主动斜杠命令与 MapReduce 上下文折叠/按需检索。

把设计文档 §5.4 的接线表变成可机检断言：开关/参数/工具面/活会话队列/
MapReduce 服务/会话隔离索引/指针注入/默认不可见检索/状态机登记。
任何一处漏接或回退到旧路径，本脚本失败。

用法：
  python non_deliverables_tools/scripts/Verify-AiSlashMapWiring.py
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

FLAGS = [
    ("AiSlashInvoke", None),
    ("AiSlashInvokeShadow", "AiSlashInvoke"),
    ("AiSlashInvokeCompact", "AiSlashInvoke"),
    ("ContextMapFold", None),
    ("ContextMapFoldShadow", "ContextMapFold"),
    ("ContextMapRetrieval", "ContextMapFold"),
]
PARAMS = [
    "ContextMapFold.ChunkTokenBudget",
    "ContextMapFold.MapSummaryMaxTokens",
    "ContextMapFold.ReduceMaxTokens",
    "ContextMapFold.WriteTimeoutMs",
    "ContextMapRetrieval.MaxTokens",
]

REQUIRED_FILES = [
    "modules/abstractions/abstractions_primitives_shared/shared/JccAiContextMapMode.cs",
    "modules/abstractions/abstractions_interfaces/interfaces/chat/IAiSlashInvokeQueue.cs",
    "modules/abstractions/abstractions_interfaces/interfaces/llm/IContextMapIndexStore.cs",
    "modules/mcp/mcp_tool_handlers/dev/AiSlashToolHandlers.cs",
    "modules/mcp/mcp_tool_handlers/dev/RecallMapToolHandlers.cs",
    "modules/cognition/brain_context_compact/core/AiSlashInvokeStateMachine.cs",
    "modules/cognition/brain_context_compact/core/ContextMapFoldStateMachine.cs",
    "modules/cognition/brain_context_compact/core/ContextMapFoldOptions.cs",
    "modules/cognition/brain_context_compact/core/IContextMapFoldService.cs",
    "modules/cognition/brain_context_compact/services/core/AiSlashInvokeQueue.cs",
    "modules/cognition/brain_context_compact/services/core/ContextMapFoldService.cs",
    "modules/cognition/brain_context_compact/services/core/SessionChunkPartitioner.cs",
    "modules/cognition/brain_context_compact/services/core/FileContextMapIndexStore.cs",
    "modules/cognition/brain_context_services/admin/handlers/MapFoldHistoryHandler.cs",
    "resources/config/ai_slash_allowlist.yaml",
]


def read(rel: str) -> str:
    path = ROOT / rel
    return path.read_text(encoding="utf-8-sig") if path.is_file() else ""


def check_flags(problems: list[str]) -> None:
    enum_text = read("modules/abstractions/abstractions_primitives_shared/shared/JccFeatureFlag.cs")
    helper_text = read("modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs")
    yaml_text = read("resources/config/feature_flags/flags.yaml")
    for key, parent in FLAGS:
        if not re.search(rf"\b{re.escape(key)}\b", enum_text):
            problems.append(f"JccFeatureFlag 缺枚举项 {key}")
        if f"{key}Enabled" not in helper_text:
            problems.append(f"JccFeatureFlags 缺 {key}Enabled")
        block = re.search(rf"(?m)^\s*-\s*key:\s*{re.escape(key)}\s*$(.*?)(?=^\s*-\s*key:|\Z)", yaml_text, re.S)
        if not block:
            problems.append(f"flags.yaml 缺 {key}")
            continue
        text = block.group(1)
        if "env:" not in text or "type: bool" not in text or "default:" not in text or "fail_safe:" not in text:
            problems.append(f"flags.yaml 的 {key} 缺 env/type/default/fail_safe")
        if parent:
            m = re.search(r"(?m)^\s*parent:\s*(\S+)\s*$", text)
            if not m or m.group(1) != parent:
                problems.append(f"flags.yaml 的 {key} parent 应为 {parent}")

    params_text = read("resources/config/feature_flags/params-cognition.yaml")
    for key in PARAMS:
        if not re.search(rf"(?m)^\s*-\s*key:\s*{re.escape(key)}\s*$", params_text):
            problems.append(f"params-cognition.yaml 缺参数 {key}")

    mode_text = read("modules/abstractions/abstractions_primitives_shared/shared/JccAiContextMapMode.cs")
    for symbol in ["AiSlashEnabled", "AiSlashShadow", "AiSlashCompactAllowed", "MapFoldEnabled", "MapFoldShadow", "Retrieval"]:
        if symbol not in mode_text:
            problems.append(f"JccAiContextMapMode 缺属性 {symbol}")


def check_tool_names(problems: list[str]) -> None:
    names_text = read("modules/abstractions/abstractions_primitives_utils/src/constants/tool_names_ext/SystemToolName.cs")
    if not re.search(r'\[EnumValue\("slash_call"\)\]', names_text):
        problems.append("SystemToolName 缺 slash_call")
    if not re.search(r'\[EnumValue\("recall_map"\)\]', names_text):
        problems.append("SystemToolName 缺 recall_map")


def check_wiring(problems: list[str]) -> None:
    # 允许列表 fail-closed：只有 compact 可被 AI 主动调用
    allow_text = read("resources/config/ai_slash_allowlist.yaml")
    if "compact" not in allow_text and "commands:" not in allow_text:
        problems.append("ai_slash_allowlist.yaml 缺 compact 白名单条目")
    for dangerous in ("exit", "clear", "reset_config"):
        if re.search(rf"(?m)^\s*-\s*{dangerous}\s*$", allow_text):
            problems.append(f"ai_slash_allowlist.yaml 不得放行 {dangerous}")

    mcp_parts = read("modules/composition/composition/dependency_injection/infrastructure/McpParts.cs")
    for token in ["slash_call", "recall_map", "JccAiContextMapMode"]:
        if token not in mcp_parts:
            problems.append(f"McpParts 缺工具门控/接线: {token}")

    effective = read("modules/abstractions/abstractions_primitives_tools/src/cli_nodes/exposure/EffectiveTools.cs")
    for token in ["slash_call", "recall_map"]:
        if token in effective:
            problems.append(f"EffectiveTools 禁止把动态工具装进 tools 字段: {token}")
    if "GetAllCommands" in effective:
        problems.append("EffectiveTools 不得遍历全部斜杠命令（防首轮工具面膨胀）")
    announcer = read("modules/abstractions/abstractions_primitives_tools/src/cli_nodes/exposure/ToolExposureAnnouncer.cs")
    if "DynamicTools" not in announcer:
        problems.append("ToolExposureAnnouncer 未输出动态工具公告（应只通过聊天记录暴露）")
    cli_cmd = read("modules/apps/cli/core/commands/core/DynamicToolCliCommand.cs")
    for token in ["slash_call", "recall_map", "EnqueueAsync"]:
        if token not in cli_cmd:
            problems.append(f"DynamicToolCliCommand 缺动态入口直达能力: {token}")

    session = read("modules/apps/engine/adapters/SessionController.Processing.cs")
    if "DrainPendingAiSlash" not in session:
        problems.append("SessionController.Processing.cs 未接回合末 AI 斜杠队列消费（DrainPendingAiSlash）")
    if "IContextMapFoldService" not in session:
        problems.append("SessionController.Processing.cs 未接 IContextMapFoldService")

    compact_cmd = read("modules/composition/slash/brain/session/CompactCommand.cs")
    if "IContextMapFoldService" not in compact_cmd:
        problems.append("CompactCommand.cs 未接 IContextMapFoldService（手动/AI 压缩会绕过 map 路径）")

    history = read("modules/cognition/brain_context_services/admin/handlers/MapFoldHistoryHandler.cs")
    if "[context-map:" not in history:
        problems.append("MapFoldHistoryHandler 未注入 [context-map: root=...] 指针")
    if "recall_map" not in history:
        problems.append("MapFoldHistoryHandler 指针未包含 recall_map 引用")

    # 用户压缩模式入口：/compaction 配置策略与模型主动压缩，默认 Claude Code；请求级微压缩与手动 handoff 必须接线。
    compaction_mode = read("modules/abstractions/abstractions_primitives_shared/shared/JccCompactionMode.cs")
    for token in ["enum CompactionStrategy", "ClaudeCode", "MapReduce", "Handoff", "JccCompactionMode"]:
        if token not in compaction_mode:
            problems.append(f"JccCompactionMode.cs 缺用户压缩模式解析符号: {token}")
    compaction_cmd = read("modules/composition/slash/brain/session/CompactionCommand.cs")
    for token in ["CompactionCommand", "ConfigKeys.CompactionMode", "ConfigKeys.CompactionModelProactive", "JccCompactionRuntime"]:
        if token not in compaction_cmd:
            problems.append(f"CompactionCommand.cs 缺用户配置接线: {token}")
    context_manager = read("modules/cognition/brain_context_services/context/ChatContextManager.cs")
    for token in ["CompactionPlanCatalog.BuildRequestPipeline", "CompactionRequestContext", "GetCanonicalMessageListAsync"]:
        if token not in context_manager:
            problems.append(f"ChatContextManager 未接组合式请求级压缩管线: {token}")
    compact_cmd = read("modules/composition/slash/brain/session/CompactCommand.cs")
    for token in ["IComposableCompactionService", "GetCanonicalMessageListAsync"]:
        if token not in compact_cmd:
            problems.append(f"CompactCommand.cs 未接组合式持久化压缩: {token}")
    if "IContextHandoffService" not in compact_cmd:
        problems.append("CompactCommand.cs 缺少旧 DI 的 IContextHandoffService 回退")
    service_catalog = read("resources/composition/services/context.yaml")
    if "IComposableCompactionService" not in service_catalog:
        problems.append("resources/composition/services/context.yaml 未登记 IComposableCompactionService")

    tool_spec_store = read("modules/cognition/brain_context_services/context/ToolSpecStore.cs")
    if "recall_map" not in tool_spec_store:
        problems.append("ToolSpecStore 未把 recall_map 登记为显式延迟工具")

    extractor = read("modules/cognition/brain_context_core/services/ToolReferenceExtractor.cs")
    if "ToolReferences" not in extractor:
        problems.append("ToolReferenceExtractor 缺 ToolReferences 元数据解析")

    handler = read("modules/mcp/mcp_tool_handlers/dev/AiSlashToolHandlers.cs")
    if "SlashCommandRunner." in handler or "JoinCode.Cli.Commands.SlashCommandRunner" in handler:
        problems.append("AiSlashToolHandlers 禁止直接执行 SlashCommandRunner（必须入队到回合末）")
    if "IAiSlashInvokeQueue" not in handler:
        problems.append("AiSlashToolHandlers 未接触发队列 IAiSlashInvokeQueue")

    # 首轮基础工具仍只有 4 个，不把 97 个命令塞进 base.yaml
    base_text = read("resources/tools/base.yaml")
    if "slash_call" in base_text or "recall_map" in base_text:
        problems.append("base.yaml 不得直接加入 slash_call/recall_map（动态工具只走聊天记录公告 + jcc tool call）")

    ctx_services = read("resources/composition/services/context.yaml")
    for typ in ["Core.Context.Compact.AiSlashInvokeQueue", "Core.Context.Compact.ContextMapFoldService",
                "Core.Context.Compact.FileContextMapIndexStore", "Core.Context.MapFoldHistoryHandler"]:
        if typ not in ctx_services:
            problems.append(f"context.yaml 缺服务登记 {typ}")


def check_state_machines(problems: list[str]) -> None:
    text = read("resources/jcca/state_machines.yaml")
    for sm_id, typ in [("ai-slash-invoke", "AiSlashInvokeStateMachine"),
                       ("context-map-fold", "ContextMapFoldStateMachine")]:
        if f"id: {sm_id}" not in text or typ not in text:
            problems.append(f"state_machines.yaml 缺状态机登记 {sm_id} / {typ}")


def main() -> int:
    problems: list[str] = []
    for rel in REQUIRED_FILES:
        if not (ROOT / rel).is_file():
            problems.append(f"缺文件 {rel}")
    check_flags(problems)
    check_tool_names(problems)
    check_wiring(problems)
    check_state_machines(problems)
    if problems:
        print(f"[FAIL] AI 斜杠与上下文地图接线失败（{len(problems)} 项）:")
        for item in problems:
            print(f"  - {item}")
        return 1
    print("[OK] AI 斜杠与上下文地图接线一致：6 开关 / 5 参数 / 2 状态机 / 工具门控 / 活会话队列 / map 索引与指针 / 默认不可见检索 / 用户压缩模式入口")
    return 0


if __name__ == "__main__":
    sys.exit(main())
