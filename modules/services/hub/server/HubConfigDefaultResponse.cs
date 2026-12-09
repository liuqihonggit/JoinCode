namespace Core.Hub.Server;

/// <summary>/config/default 端点响应 DTO — 下发默认供应商配置供客户端首次启动使用。</summary>
public sealed class HubConfigDefaultResponse {
    /// <summary>供应商配置字典。</summary>
    [JsonPropertyName("vendor")]
    public Dictionary<string, VendorConfigEntry> Vendor { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>当前默认供应商。</summary>
    [JsonPropertyName("currentProfile")]
    public string CurrentProfile { get; init; } = string.Empty;

    /// <summary>
    /// 目录里是否有任意供应商已配置凭据（环境变量或 auth.yml）。
    /// 客户端登录态判据 — Hub 模式下客户端本地 <c>Provider.ApiKey</c> 恒为空（凭据由 Hub 持有），
    /// 不能用它判断"未登录"，否则有 Key 的用户也会被 TUI 登录门拦死（TASK188）。
    /// </summary>
    [JsonPropertyName("loggedIn")]
    public bool LoggedIn { get; init; }
}
