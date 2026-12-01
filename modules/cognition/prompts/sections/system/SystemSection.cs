namespace Core.Prompts.Sections;

/// <summary>
/// 系统部分 - 核心系统规则
/// </summary>
[PromptSection(Name = "system")]
public static class SystemSection {
    /// <summary>
    /// 创建核心系统规则提示词部分（正文见 resources/prompts/sections/system/system.yml）。
    /// </summary>
    /// <returns>缓存系统提示词部分。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("system", () => SectionResources.Content("system"));
    }
}
