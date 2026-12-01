namespace Core.Prompts.Sections;

/// <summary>
/// 默认Agent提示词部分 - 用于Subagent的默认提示词
/// </summary>
[PromptSection(Name = "default_agent_prompt", InjectOn = PromptSectionInject.AgentMode)]
public static class DefaultAgentPromptSection {
    /// <summary>
    /// 创建 default_agent_prompt 提示词部分（正文见 resources/prompts/sections/agent/default_agent_prompt.yml）。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("default_agent_prompt", () => SectionResources.Content("default_agent_prompt"));
    }
}