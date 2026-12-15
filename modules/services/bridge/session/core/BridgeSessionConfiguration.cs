namespace Core.Bridge;

/// <summary>
/// Bridge 会话配置
/// </summary>
public sealed partial class BridgeSessionConfiguration {
    /// <summary>会话超时时间（默认 30 分钟）</summary>
    public TimeSpan SessionTimeout { get; init; } = FeatureFlagCatalog.GetTimeSpan("BridgeSessionConfiguration.SessionTimeoutMs");

    /// <summary>过期清理检查间隔（默认 5 分钟）</summary>
    public TimeSpan CleanupInterval { get; init; } = FeatureFlagCatalog.GetTimeSpan("BridgeSessionConfiguration.CleanupIntervalMs");

    /// <summary>最大活跃会话数</summary>
    public int MaxActiveSessions { get; init; } = 100;

    /// <summary>默认构造函数，使用默认配置值</summary>
    public BridgeSessionConfiguration() { }

    /// <summary>
    /// 从 BridgeConfig 构造会话配置
    /// </summary>
    /// <param name="config">Bridge 配置</param>
    public BridgeSessionConfiguration(BridgeConfig config) {
        SessionTimeout = TimeSpan.FromMinutes(config.SessionTimeoutMinutes);
        MaxActiveSessions = config.MaxSessions;
    }
}
