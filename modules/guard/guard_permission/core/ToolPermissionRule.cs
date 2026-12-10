namespace Core.Configuration;

/// <summary>
/// 工具权限规则
/// 对齐 TS 版 PermissionRuleValue — 支持 ToolName 级和 RuleContent 级（如 domain:xxx.com）匹配
/// </summary>
public sealed record ToolPermissionRule {
    /// <summary>规则值（工具名）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 工具名称（兼容旧配置，委托到 Value）
    /// </summary>
    public string ToolName { get => Value; init => Value = value; }

    /// <summary>
    /// 规则内容 — 用于细粒度匹配，格式为 "domain:hostname"
    /// 对齐 TS 版 ruleContent — web_fetch 工具使用 "domain:example.com" 格式
    /// 为空时仅匹配 ToolName
    /// </summary>
    public string? RuleContent { get; init; }

    /// <summary>
    /// 规则来源 — settings 热加载重建时只替换 Settings/Runtime 规则，保留 Unknown 基线规则（内置/CLI）。
    /// 不参与 settings.json 序列化（settings 只存规则字符串）。
    /// </summary>
    [JsonIgnore]
    public PermissionRuleOrigin Origin { get; init; } = PermissionRuleOrigin.Unknown;
}
