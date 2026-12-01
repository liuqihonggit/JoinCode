namespace Core.Prompts.Sections;

/// <summary>
/// 谨慎执行操作部分
/// </summary>
[PromptSection(Name = "actions")]
public static class ActionsSection {
    /// <summary>
    /// 创建谨慎执行操作 Section 实例（内容缓存；正文见 resources/prompts/sections/workflow/actions.yml）。
    /// </summary>
    /// <returns>谨慎执行操作 Section 实例。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("actions", () => SectionResources.Content("actions"));
    }
}
