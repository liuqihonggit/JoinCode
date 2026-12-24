namespace Core.Bridge;

/// <summary>
/// 会话快照 - 用于崩溃恢复
/// </summary>
public sealed class BridgeSessionSnapshot {
    /// <summary>会话唯一标识</summary>
    public required SessionId SessionId { get; init; }
    /// <summary>客户端标识</summary>
    public required ClientId ClientId { get; init; }
    /// <summary>会话状态</summary>
    public required BridgeSessionStatus State { get; init; }
    /// <summary>快照捕获时间（UTC）</summary>
    public required DateTimeOffset CapturedAt { get; init; }
}
