namespace Core.Prompts.Sections;

/// <summary>
/// 协调器模式提示词部分
/// <para>正文见 <c>resources/prompts/sections/agent/coordinator.yml</c> 的 <c>body</c> 块；
/// 正文里含示例用的双花括号占位（如 <c>{{agentId}}</c>），因此按原文取出后由 C# 显式替换工具名，
/// 不走渲染路径（渲染会把这些示例占位当成参数而报错）。</para>
/// </summary>
[PromptSection(Name = "coordinator", InjectOn = PromptSectionInject.CoordinatorMode, IsDynamic = true)]
public static class CoordinatorSection {
    /// <summary>
    /// 获取内容（从枚举常量读取工具名称）
    /// </summary>
    public static string? GetContent() {
        return GetCoordinatorSystemPrompt(
            AgentToolName.Agent.ToValue(),
            AgentToolName.AgentSendMessage.ToValue(),
            AgentToolName.AgentStop.ToValue());
    }

    /// <summary>
    /// 获取协调器系统提示词
    /// </summary>
    public static string GetCoordinatorSystemPrompt(string agentToolName, string sendMessageToolName, string taskStopToolName) {
        return SectionResources.Block("coordinator", "body")
            .Replace("{{agent_tool}}", agentToolName, StringComparison.Ordinal)
            .Replace("{{send_message_tool}}", sendMessageToolName, StringComparison.Ordinal)
            .Replace("{{task_stop_tool}}", taskStopToolName, StringComparison.Ordinal)
            .Replace("{{agent_send_message}}", AgentToolNameEnumConstants.AgentSendMessage, StringComparison.Ordinal)
            .Replace("{{skill_tool}}", SkillToolNameEnumConstants.Skill, StringComparison.Ordinal);
    }
}
