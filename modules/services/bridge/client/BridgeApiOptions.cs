namespace Core.Bridge;

/// <summary>
/// Bridge API 选项 - 远程 API 通信配置
/// </summary>
public sealed partial class BridgeApiOptions : ServiceEntity {
    /// <summary>默认重试次数</summary>
    public static readonly int DefaultMaxRetries = FeatureFlagCatalog.GetInt("BridgeApiOptions.DefaultMaxRetries"); // yaml默认 3

    /// <summary>默认重试基础延迟（毫秒）</summary>
    public static readonly int DefaultRetryBaseDelayMs = FeatureFlagCatalog.GetInt("BridgeApiOptions.DefaultRetryBaseDelayMs"); // yaml默认 1000

    /// <summary>默认 API 超时（秒）</summary>
    public static readonly int DefaultTimeoutSeconds = FeatureFlagCatalog.GetInt("BridgeApiOptions.DefaultTimeoutSeconds"); // yaml默认 30

    /// <summary>默认 OAuth 重试超时（毫秒）</summary>
    public static readonly int DefaultOAuthRetryTimeoutMs = FeatureFlagCatalog.GetInt("BridgeApiOptions.DefaultOAuthRetryTimeoutMs"); // yaml默认 30_000

    /// <summary>API 基础 URL</summary>
    [JsonPropertyName("baseUrl")]
    public string BaseUrl { get; init; } = JccEndpoints.DefaultBridgeLocal;

    /// <summary>API 密钥</summary>
    [JsonPropertyName("apiKey")]
    public string? ApiKey { get; init; }

    /// <summary>请求超时</summary>
    [JsonPropertyName("timeout")]
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(DefaultTimeoutSeconds);

    /// <summary>最大重试次数</summary>
    [JsonPropertyName("maxRetries")]
    public int MaxRetries { get; init; } = DefaultMaxRetries;

    /// <summary>重试基础延迟</summary>
    [JsonPropertyName("retryBaseDelayMs")]
    public int RetryBaseDelayMs { get; init; } = DefaultRetryBaseDelayMs;

    /// <summary>
    /// 获取当前访问令牌 — 对齐 TS 端 resolveAuth()
    /// 提供后，需要 OAuth 重试的 API 方法将使用动态 token
    /// 未提供时，使用构造时固定的 ApiKey
    /// </summary>
    public Func<string?>? GetAccessToken { get; init; }

    /// <summary>
    /// 401 认证失败回调 — 对齐 TS 端 deps.onAuth401
    /// 刷新 token，返回 true 表示成功
    /// </summary>
    public Func<string, Task<bool>>? OnAuth401 { get; init; }

    /// <summary>是否启用 OAuth 重试（GetAccessToken 和 OnAuth401 均提供时启用）</summary>
    [JsonIgnore]
    public bool IsOAuthRetryEnabled => GetAccessToken is not null && OnAuth401 is not null;

    /// <summary>
    /// 组织 UUID — 对齐 TS 端 x-organization-uuid header
    /// Bridge API 需要此 header 进行组织级路由
    /// </summary>
    [JsonPropertyName("orgUUID")]
    public string? OrgUUID { get; init; }

    /// <summary>
    /// 获取受信设备令牌 — 对齐 TS 端 deps.getTrustedDeviceToken
    /// v1 路径: 每次请求时延迟调用，非空则附加 X-Trusted-Device-Token header
    /// </summary>
    [JsonIgnore]
    public Func<string?>? GetTrustedDeviceToken { get; init; }

    /// <summary>默认构造函数</summary>
    public BridgeApiOptions() { }

    /// <summary>
    /// 从 Bridge 配置构造 API 选项
    /// </summary>
    /// <param name="config">Bridge 配置</param>
    public BridgeApiOptions(BridgeConfig config) {
        BaseUrl = string.IsNullOrEmpty(config.ApiBaseUrl) ? JccEndpoints.DefaultBridgeLocal : config.ApiBaseUrl;
        ApiKey = config.ApiKey.Reveal();
        Timeout = TimeSpan.FromSeconds(config.ApiTimeoutSeconds);
    }
}
