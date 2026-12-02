namespace Core.Prompts.Sections;

/// <summary>
/// 死锁与并发审计规则的提示词部分；关键词触发注入。
/// </summary>
[PromptSection(Name = "deadlock_audit",
    InjectOn = PromptSectionInject.Keyword)]
public static class DeadlockAuditSection {
    /// <summary>
    /// 获取 deadlock_audit 部分内容；死锁与并发审计规则文本
    /// （正文见 resources/prompts/sections/domain/deadlock_audit.yml）。
    /// </summary>
    public static string GetContent() => SectionResources.Content("deadlock_audit");

    /// <summary>
    /// 创建 deadlock_audit 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("deadlock_audit", GetContent);
    }
}