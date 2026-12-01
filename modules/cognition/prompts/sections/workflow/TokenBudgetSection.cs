
namespace Core.Prompts.Sections;

/// <summary>
/// Token预算部分 - 当用户指定token目标时的指导
/// </summary>
[PromptSection(Name = "token_budget")]
public static class TokenBudgetSection {
    /// <summary>
    /// 获取 Token 预算部分的提示词内容
    /// （正文见 resources/prompts/sections/workflow/token_budget.yml）。
    /// <para>即使没有活跃的预算，也保留这个 section，因为"当用户指定..."的措辞使其在没有预算时成为无操作。</para>
    /// </summary>
    /// <returns>Token 预算指导文本；始终非空。</returns>
    public static string? GetContent() => SectionResources.Content("token_budget");

    /// <summary>
    /// 创建 Token 预算 Section 实例（内容缓存）。
    /// </summary>
    /// <returns>Token 预算 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("token_budget", GetContent);
}
