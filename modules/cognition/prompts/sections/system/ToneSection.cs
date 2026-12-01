namespace Core.Prompts.Sections;

/// <summary>
/// 语气和风格部分
/// </summary>
[PromptSection(Name = "tone")]
public static class ToneSection {
    /// <summary>
    /// 创建语气和风格提示词部分（正文见 resources/prompts/sections/system/tone.yml）。
    /// </summary>
    /// <returns>缓存系统提示词部分。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("tone", () => SectionResources.Content("tone"));
    }
}
