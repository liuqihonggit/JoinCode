namespace Core.Prompts.Sections;

/// <summary>
/// Agent笔记部分 - Subagent/Agent的注意事项
/// </summary>
[PromptSection(Name = "agent_notes", InjectOn = PromptSectionInject.AgentMode)]
public static class AgentNotesSection {
    /// <summary>
    /// 创建 agent_notes 提示词部分（正文见 resources/prompts/sections/agent/agent_notes.yml）。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("agent_notes", () => SectionResources.Content("agent_notes"));
    }
}