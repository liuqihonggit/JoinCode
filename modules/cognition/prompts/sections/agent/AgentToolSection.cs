namespace Core.Prompts.Sections;

/// <summary>
/// Agent工具部分 - 如何使用Agent/Subagent
/// 对齐 TS shouldInjectAgentListInMessages = true 模式：
/// Agent 列表通过 system-reminder 附件注入，系统提示词只引用
/// </summary>
[PromptSection(Name = "agent_tool")]
public static class AgentToolSection {
    /// <summary>
    /// Subagent 使用指导（正文见 resources/prompts/sections/agent/agent_tool.yml 的同名块）。
    /// </summary>
    internal static string SubagentUsageGuidance =>
        SectionResources.Block("agent_tool", "subagent_usage_guidance");

    /// <summary>
    /// 获取 agent_tool 部分内容；协调者模式返回工作者调度提示，否则返回 Agent 工具使用指南
    /// （正文见 resources/prompts/sections/agent/agent_tool.yml，工具名由 C# 注入）。
    /// </summary>
    public static string? GetContent() {
        var isCoordinator = PromptConfigSnapshot.Current.IsCoordinatorMode;
        if (isCoordinator) {
            return SectionResources.RenderBlock("agent_tool", "coordinator",
                ("agent", AgentToolNameEnumConstants.Agent));
        }

        return SectionResources.Render("agent_tool",
            ("agent", AgentToolNameEnumConstants.Agent),
            ("subagent_usage_guidance", SubagentUsageGuidance));
    }

    /// <summary>
    /// 创建 agent_tool 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("agent_tool", GetContent);

    /// <summary>
    /// 获取工具描述 — 供 ToolListingService 复用
    /// </summary>
    internal static string GetToolsDescription(JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition agent) {
        if (agent.Tools is { Count: > 0 } tools && agent.DisallowedTools is { Count: > 0 } disallowedTools) {
            var denySet = new HashSet<string>(disallowedTools);
            var effectiveTools = tools.Where(t => !denySet.Contains(t)).ToList();
            return effectiveTools.Count == 0 ? "无" : string.Join(", ", effectiveTools);
        }

        if (agent.Tools is { Count: > 0 } toolsOnly) return string.Join(", ", toolsOnly);
        if (agent.DisallowedTools is { Count: > 0 } disallowedOnly) return $"除 {string.Join(", ", disallowedOnly)} 外的所有工具";

        return "所有工具";
    }
}
