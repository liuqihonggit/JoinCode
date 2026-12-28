namespace Core.Prompts.Sections;

/// <summary>
/// 验收优先工作流总纲（常驻段）：只在 <c>PromptWorkflowInvertedContent</c> 开启时输出，关闭返回 null 不占前缀字节。
/// </summary>
[PromptSection(Name = "acceptance_first", InjectOn = PromptSectionInject.None)]
public static class AcceptanceFirstSection {
    /// <summary>
    /// 创建验收优先段落快照（内容见 resources/prompts/sections/rules/acceptance_first.yml）。
    /// </summary>
    /// <returns>系统提示词段落。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("acceptance_first", GetContent);

    /// <summary>
    /// 读取验收优先段落正文；内容开关关闭时返回 <see langword="null"/>。
    /// </summary>
    /// <returns>段落正文或 null。</returns>
    public static string? GetContent() =>
        JccPromptWorkflowMode.InvertedContent ? SectionResources.Content("acceptance_first") : null;
}