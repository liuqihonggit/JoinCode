namespace Core.Prompts.Sections;

/// <summary>
/// 编码哲学部分 - AI助手核心设计哲学与编码准则（始终注入，精简版）
/// </summary>
[PromptSection(Name = "coding_philosophy")]
public static class CodingPhilosophySection {
    /// <summary>
    /// 创建编码哲学 Section 实例（内容缓存；正文见 resources/prompts/sections/workflow/coding_philosophy.yml）。
    /// </summary>
    /// <returns>编码哲学 Section 实例。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("coding_philosophy", () => SectionResources.Content("coding_philosophy"));
    }
}
