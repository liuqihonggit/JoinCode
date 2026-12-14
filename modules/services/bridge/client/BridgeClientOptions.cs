namespace Core.Bridge;

/// <summary>
/// Bridge 客户端选项
/// </summary>
public partial class BridgeClientOptions {
    // 默认配置常量
    /// <summary>默认轮询间隔（毫秒）</summary>
    public static readonly int DefaultPollingIntervalMs = FeatureFlagCatalog.GetInt("BridgeClientOptions.DefaultPollingIntervalMs"); // yaml默认 100
    /// <summary>默认错误重试延迟（毫秒）</summary>
    public static readonly int DefaultErrorRetryDelayMs = FeatureFlagCatalog.GetInt("BridgeClientOptions.DefaultErrorRetryDelayMs"); // yaml默认 1000
    /// <summary>默认心跳间隔（毫秒）</summary>
    public static readonly int DefaultHeartbeatIntervalMs = FeatureFlagCatalog.GetInt("BridgeClientOptions.DefaultHeartbeatIntervalMs"); // yaml默认 30000
    /// <summary>默认消息去重容量</summary>
    public static readonly int DefaultMessageDeduplicationCapacity = FeatureFlagCatalog.GetInt("BridgeClientOptions.DefaultMessageDeduplicationCapacity"); // yaml默认 1000
    /// <summary>默认请求超时（秒）</summary>
    public static readonly int DefaultRequestTimeoutSeconds = FeatureFlagCatalog.GetInt("BridgeClientOptions.DefaultRequestTimeoutSeconds"); // yaml默认 30

    /// <summary>轮询间隔（毫秒）</summary>
    public int PollingIntervalMs { get; init; } = DefaultPollingIntervalMs;

    /// <summary>错误重试延迟（毫秒）</summary>
    public int ErrorRetryDelayMs { get; init; } = DefaultErrorRetryDelayMs;

    /// <summary>心跳间隔（毫秒）</summary>
    public int HeartbeatIntervalMs { get; init; } = DefaultHeartbeatIntervalMs;

    /// <summary>消息去重容量</summary>
    public int MessageDeduplicationCapacity { get; init; } = DefaultMessageDeduplicationCapacity;

    /// <summary>默认请求超时</summary>
    public TimeSpan DefaultRequestTimeout { get; init; } = TimeSpan.FromSeconds(DefaultRequestTimeoutSeconds);

    /// <summary>
    /// 创建默认配置的选项实例
    /// </summary>
    public static BridgeClientOptions CreateDefault() => new();
}
