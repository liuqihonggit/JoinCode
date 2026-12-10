namespace Core.Bridge;

/// <summary>
/// Bridge 客户端选项
/// </summary>
public partial class BridgeClientOptions {
    // 默认配置常量
    /// <summary>默认轮询间隔（毫秒）</summary>
    public const int DefaultPollingIntervalMs = 100;
    /// <summary>默认错误重试延迟（毫秒）</summary>
    public const int DefaultErrorRetryDelayMs = 1000;
    /// <summary>默认心跳间隔（毫秒）</summary>
    public const int DefaultHeartbeatIntervalMs = 30000;
    /// <summary>默认消息去重容量</summary>
    public const int DefaultMessageDeduplicationCapacity = 1000;
    /// <summary>默认请求超时（秒）</summary>
    public const int DefaultRequestTimeoutSeconds = 30;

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
