namespace Core.Prompts.Sections;

/// <summary>
/// 审核鱼群工作流 Section — 主代理协议说明（/review 或自然语言「审核这个 PR」触发）；
/// 总开关或工作流子开关关闭时返回 null，不注入任何内容。
/// </summary>
[PromptSection(Name = "review_workflow", InjectOn = PromptSectionInject.AgentMode)]
public static class ReviewWorkflowSection {
    /// <summary>
    /// 获取审核鱼群工作流协议说明；关闭时返回空串（供关键词映射器生成静态字段使用）。
    /// </summary>
    /// <returns>协议说明文本；关闭时为空串。</returns>
    public static string GetContent() =>
        ReviewWorkflowRegistry.IsWorkflowEnabled ? SectionResources.Content("review_workflow") : string.Empty;

    /// <summary>
    /// 创建审核鱼群工作流 Section（内容缓存，进程内开关状态固定）。
    /// </summary>
    /// <returns>审核鱼群工作流 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("review_workflow", GetContentOrNull);

    private static string? GetContentOrNull() =>
        ReviewWorkflowRegistry.IsWorkflowEnabled ? SectionResources.Content("review_workflow") : null;
}
