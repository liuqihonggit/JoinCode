namespace Core.Configuration;

/// <summary>
/// 权限配置 — 对齐 TS 版 PermissionsSchema
/// </summary>
public sealed class PermissionsSettings {
    /// <summary>允许的工具匹配规则列表</summary>
    [JsonPropertyName("allow")]
    public List<string> Allow { get; init; } = [];

    /// <summary>拒绝的工具匹配规则列表</summary>
    [JsonPropertyName("deny")]
    public List<string> Deny { get; init; } = [];

    /// <summary>需要询问确认的工具匹配规则列表</summary>
    [JsonPropertyName("ask")]
    public List<string> Ask { get; init; } = [];

    /// <summary>
    /// 默认权限模式: default, plan, autoAccept
    /// </summary>
    [JsonPropertyName("defaultMode")]
    public string? DefaultMode { get; init; }

    /// <summary>
    /// 额外允许的目录
    /// </summary>
    [JsonPropertyName("additionalDirectories")]
    public List<string> AdditionalDirectories { get; init; } = [];

    /// <summary>
    /// 是否禁用绕过权限模式 — 对齐 TS 版 disableBypassPermissionsMode
    /// </summary>
    [JsonPropertyName("disableBypassPermissionsMode")]
    public string? DisableBypassPermissionsMode { get; init; }

    /// <summary>
    /// 工具白名单/黑名单覆盖 — 增量合并到硬编码默认值
    /// 格式: { "auto": { "allow": ["bash"], "deny": [] }, "plan": { "deny": ["web_fetch"] } }
    /// </summary>
    [JsonPropertyName("toolOverrides")]
    public Dictionary<string, ToolOverrideEntry> ToolOverrides { get; init; } = [];
}
