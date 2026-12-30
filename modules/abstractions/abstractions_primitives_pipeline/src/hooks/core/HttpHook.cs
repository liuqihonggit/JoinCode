namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// HTTP 钩子
/// </summary>
public sealed record HttpHook : HookCommand {
    public override string Type => HookTypeEnumConstants.Http;

    /// <summary>
    /// POST URL（http/https 绝对地址）
    /// </summary>
    public required HttpUrl Url { get; init; }

    /// <summary>
    /// 额外请求头
    /// </summary>
    public Dictionary<string, string>? Headers { get; init; }

    /// <summary>
    /// 允许的环境变量列表（用于请求头插值）
    /// </summary>
    public IReadOnlyList<string>? AllowedEnvVars { get; init; }

    public override string GetDisplayText() {
        return StatusMessage ?? Url.ToString();
    }

    public override bool IsEqualTo(HookCommand other) {
        if (other is not HttpHook http) return false;
        if (!base.IsEqualTo(other)) return false;

        return Url == http.Url;
    }
}
