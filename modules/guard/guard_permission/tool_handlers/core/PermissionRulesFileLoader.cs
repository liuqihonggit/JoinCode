namespace Core.Permission;

/// <summary>
/// 权限规则文件加载器（TASK070 P1-P2/DSG046 — settings.json permissions 规则的唯一加载实现）：
/// 启动加载（ServiceRegistration 构造 PermissionConfig）与运行期热加载（PermissionChecker mtime 检查）
/// 共用同一实现 — 单一数据源，禁止双处维护。解析委托 <see cref="PermissionRuleParser"/>。
/// <para>TASK160 — 每次加载都重建 settings 段：删除的 allow/deny/ask/toolOverride 必须撤回；
/// 仅保留 <see cref="PermissionRuleOrigin.Unknown"/> 基线规则（内置默认/CLI/测试注入）。</para>
/// </summary>
public static class PermissionRulesFileLoader {
    /// <summary>
    /// 从 settings.json 重建 permissions 规则到配置 — allow/deny/ask/toolOverrides 四段。
    /// settings 缺失或 Permissions 段为空时仍会清空 Settings/Runtime 规则（删除即撤回），保留 Unknown 基线规则。
    /// </summary>
    /// <param name="options">权限配置（原地替换 AutoApprovedTools/AutoRejectedTools/AskRules/ToolOverrides）。</param>
    /// <param name="fs">文件系统。</param>
    /// <param name="logger">可选日志。</param>
    /// <returns>true = 已按 settings 重建；false = 读取失败，调用方应保留旧规则。</returns>
    public static async Task<bool> LoadAsync(PermissionConfig options, IFileSystem fs, ILogger? logger = null) {
        SettingsJson? settings;
        try {
            settings = await SettingsLoader.LoadUserSettings(fs).ConfigureAwait(false);
        } catch (Exception ex) {
            logger?.LogWarning(ex, "Failed to load permission settings");
            return false;
        }

        var permissions = settings?.Current?.Permissions;
        // additionalDirectories 与 allow/deny 同源：删除即撤回，否则 /add-dir --remember 保存的目录永不生效、移除后也继续放行
        options.AdditionalDirectories = permissions?.AdditionalDirectories is { Count: > 0 } directories
            ? [.. directories]
            : [];
        var allowRules = ParseSettingsRules(permissions?.Allow);
        var denyRules = ParseSettingsRules(permissions?.Deny);
        var askRules = ParseSettingsRules(permissions?.Ask);

        options.AutoApprovedTools = RebuildToolRules(options.AutoApprovedTools, allowRules);
        options.AutoRejectedTools = RebuildToolRules(options.AutoRejectedTools, denyRules);
        options.AskRules = RebuildAskRules(options.AskRules, askRules);
        options.ToolOverrides = RebuildToolOverrides(permissions?.ToolOverrides);
        return true;
    }

    /// <summary>解析 settings 规则数组 — 去重同工具+同内容，统一标记 Settings 来源。</summary>
    private static List<ToolPermissionRule> ParseSettingsRules(IReadOnlyList<string>? values) {
        var rules = new List<ToolPermissionRule>();
        if (values is null)
            return rules;

        foreach (var value in values) {
            var parsed = ParseRuleValue(value);
            if (parsed is null || rules.Any(existing => IsSameRule(existing, parsed)))
                continue;
            rules.Add(parsed);
        }

        return rules;
    }

    /// <summary>重建工具规则映射 — 保留 Unknown 基线（按内容粒度），移除 Settings/Runtime，再叠加本次 settings 规则。</summary>
    private static Structura.Collections.ImmutableHamT<string, ToolPermissionRuleGroup> RebuildToolRules(
        Structura.Collections.ImmutableHamT<string, ToolPermissionRuleGroup> existing,
        IReadOnlyList<ToolPermissionRule> settingsRules) {
        var result = Structura.Collections.ImmutableHamT<string, ToolPermissionRuleGroup>.Empty
            .WithComparers(StringComparer.OrdinalIgnoreCase);

        foreach (var (toolName, group) in existing) {
            var baselineRules = group.Rules.Where(rule => !IsSettingsManaged(rule.Origin)).ToImmutableList();
            if (baselineRules.Count > 0)
                result = result.SetItem(toolName, new ToolPermissionRuleGroup { Rules = baselineRules });
        }

        return result.AddRange(settingsRules);
    }

    /// <summary>重建 ask 规则列表 — 保留 Unknown 基线，移除 Settings/Runtime，再叠加本次 settings 规则（防重复累积）。</summary>
    private static List<ToolPermissionRule> RebuildAskRules(
        List<ToolPermissionRule> existing,
        IReadOnlyList<ToolPermissionRule> settingsRules) {
        var result = existing.Where(rule => !IsSettingsManaged(rule.Origin)).ToList();

        foreach (var rule in settingsRules) {
            if (!result.Any(existingRule => IsSameRule(existingRule, rule)))
                result.Add(rule);
        }

        return result;
    }

    /// <summary>重建工具覆盖表 — settings 是唯一来源，删除即撤回。</summary>
    private static Structura.Collections.ImmutableHamT<string, ToolOverrideEntry> RebuildToolOverrides(
        IReadOnlyDictionary<string, ToolOverrideEntry>? settingsOverrides) {
        var result = Structura.Collections.ImmutableHamT<string, ToolOverrideEntry>.Empty
            .WithComparers(StringComparer.OrdinalIgnoreCase);

        if (settingsOverrides is null)
            return result;

        foreach (var (mode, entry) in settingsOverrides)
            result = result.SetItem(mode, entry);

        return result;
    }

    /// <summary>Settings/Runtime 规则由热加载重建；Unknown 基线规则必须保留。</summary>
    private static bool IsSettingsManaged(PermissionRuleOrigin origin) =>
        origin is PermissionRuleOrigin.Settings or PermissionRuleOrigin.Runtime;

    /// <summary>同工具 + 同内容判定 — 用于 settings 段内去重。</summary>
    private static bool IsSameRule(ToolPermissionRule left, ToolPermissionRule right) =>
        string.Equals(left.ToolName, right.ToolName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.RuleContent ?? "", right.RuleContent ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>规则串 → ToolPermissionRule — 委托 <see cref="PermissionRuleParser"/>（TASK070 P1-P2 唯一数据源）。</summary>
    private static ToolPermissionRule? ParseRuleValue(string ruleValue) {
        var parsed = PermissionRuleParser.Parse(ruleValue);
        if (parsed is null)
            return null;

        // 前缀规则保留 ":*" 后缀于 RuleContent（中间件 MatchesRule 以 EndsWith(":*") 识别前缀语义）
        var content = parsed.IsPrefix && parsed.Content is not null ? $"{parsed.Content}:*" : parsed.Content;
        return new ToolPermissionRule {
            ToolName = parsed.ToolName,
            RuleContent = content,
            Description = $"From settings.json: {ruleValue}",
            Origin = PermissionRuleOrigin.Settings,
        };
    }
}
