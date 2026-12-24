namespace Core.Bridge;

/// <summary>
/// Bridge 会话工厂 - 创建新的会话实例
/// </summary>
public sealed partial class BridgeSessionFactory {
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// 构造 BridgeSessionFactory
    /// </summary>
    /// <param name="timeProvider">可选时间提供者，默认系统时间</param>
    public BridgeSessionFactory(TimeProvider? timeProvider = null) {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// 创建新的 Bridge 会话
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="metadata">可选元数据</param>
    /// <returns>新创建的 Bridge 会话</returns>
    public BridgeSession Create(ClientId clientId, Dictionary<string, string>? metadata = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId.Value);

        var now = _timeProvider.GetUtcNow();
        return new BridgeSession {
            SessionId = SessionId.From(Guid.NewGuid().ToString("N")),
            ClientId = clientId,
            CreatedAt = now,
            LastActiveAt = now,
            Status = BridgeSessionStatus.Active,
            Metadata = metadata ?? []
        };
    }
}
