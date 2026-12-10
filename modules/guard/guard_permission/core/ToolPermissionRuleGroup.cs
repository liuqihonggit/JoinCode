namespace Core.Configuration;

/// <summary>
/// 同一工具的多条权限规则 — 按 RuleContent 去重保存，空内容代表工具级规则（TASK162）。
/// </summary>
public sealed record ToolPermissionRuleGroup {
    /// <summary>该工具的全部规则；顺序保持插入顺序。</summary>
    public ImmutableList<ToolPermissionRule> Rules { get; init; } = ImmutableList<ToolPermissionRule>.Empty;

    /// <summary>是否没有任何规则。</summary>
    public bool IsEmpty => Rules.Count == 0;

    /// <summary>新增或替换同内容规则 — 同工具同 RuleContent 只保留最新一条。</summary>
    public ToolPermissionRuleGroup Upsert(ToolPermissionRule rule) {
        var key = rule.RuleContent ?? string.Empty;
        var remaining = Rules.RemoveAll(existing => SameContent(existing.RuleContent, key));
        return this with { Rules = remaining.Add(rule) };
    }

    /// <summary>移除指定内容规则；null 表示工具级规则。</summary>
    public ToolPermissionRuleGroup RemoveContent(string? ruleContent) {
        var key = ruleContent ?? string.Empty;
        return this with { Rules = Rules.RemoveAll(existing => SameContent(existing.RuleContent, key)) };
    }

    private static bool SameContent(string? left, string right) =>
        string.Equals(left ?? string.Empty, right, StringComparison.OrdinalIgnoreCase);
}
