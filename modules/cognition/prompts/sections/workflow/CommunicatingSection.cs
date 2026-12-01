namespace Core.Prompts.Sections;

/// <summary>
/// 与用户沟通部分 - 如何编写用户-facing文本
/// </summary>
[PromptSection(Name = "communicating")]
public static class CommunicatingSection {
    /// <summary>
    /// 创建与用户沟通 Section 实例（内容缓存；正文见 resources/prompts/sections/workflow/communicating.yml）。
    /// </summary>
    /// <returns>与用户沟通 Section 实例。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("communicating", () => SectionResources.Content("communicating"));
    }
}
