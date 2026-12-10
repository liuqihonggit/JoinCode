namespace Core.Configuration;

/// <summary>
/// 工具规则映射扩展 — 统一多规则读写入口，避免消费方各自展开嵌套集合（TASK162）。
/// </summary>
public static class ToolPermissionRuleMapExtensions {
    /// <summary>展开全部工具的全部规则（按工具分组顺序）。</summary>
    public static IEnumerable<ToolPermissionRule> AllRules(
        this ImmutableHamT<string, ToolPermissionRuleGroup> rules) =>
        rules.Values.SelectMany(group => group.Rules);

    /// <summary>取某工具的规则；不存在时返回空列表。</summary>
    public static ImmutableList<ToolPermissionRule> RulesFor(
        this ImmutableHamT<string, ToolPermissionRuleGroup> rules,
        string toolName) =>
        rules.TryGetValue(toolName, out var group) ? group.Rules : ImmutableList<ToolPermissionRule>.Empty;

    /// <summary>新增或替换一条规则 — 保留同工具的其他规则。</summary>
    public static ImmutableHamT<string, ToolPermissionRuleGroup> Upsert(
        this ImmutableHamT<string, ToolPermissionRuleGroup> rules,
        ToolPermissionRule rule) {
        var group = rules.TryGetValue(rule.ToolName, out var existing)
            ? existing
            : new ToolPermissionRuleGroup();
        return rules.SetItem(rule.ToolName, group.Upsert(rule));
    }

    /// <summary>批量新增规则 — 同工具多条规则全部保留。</summary>
    public static ImmutableHamT<string, ToolPermissionRuleGroup> AddRange(
        this ImmutableHamT<string, ToolPermissionRuleGroup> rules,
        IEnumerable<ToolPermissionRule> additions) =>
        additions.Aggregate(rules, static (current, rule) => current.Upsert(rule));

    /// <summary>把单规则集合投影为多规则映射 — 供默认配置与构建器使用。</summary>
    public static ImmutableHamT<string, ToolPermissionRuleGroup> ToToolRuleMap(
        this IEnumerable<ToolPermissionRule> rules) {
        var result = ImmutableHamT<string, ToolPermissionRuleGroup>.Empty
            .WithComparers(StringComparer.OrdinalIgnoreCase);
        return result.AddRange(rules);
    }
}
