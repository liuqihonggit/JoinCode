namespace Core.Prompts.Sections;

/// <summary>
/// 性能审计规则的提示词部分；关键词触发注入。
/// </summary>
[PromptSection(Name = "performance_audit",
    InjectOn = PromptSectionInject.Keyword)]
public static class PerformanceAuditSection {
    /// <summary>
    /// 获取 performance_audit 部分内容；性能审计规则文本
    /// （正文见 resources/prompts/sections/domain/performance_audit.yml）。
    /// </summary>
    public static string GetContent() => SectionResources.Content("performance_audit");

    /// <summary>
    /// 创建 performance_audit 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("performance_audit", GetContent);
    }
}