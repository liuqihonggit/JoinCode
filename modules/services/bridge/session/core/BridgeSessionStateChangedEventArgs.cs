namespace Core.Bridge;

/// <summary>
/// 会话状态变更事件参数
/// </summary>
public sealed class BridgeSessionStateChangedEventArgs : EventArgs {
    /// <summary>会话标识</summary>
    public SessionId SessionId { get; }
    /// <summary>新状态</summary>
    public BridgeSessionStatus NewStatus { get; }
    /// <summary>前一状态，首次创建为 null</summary>
    public BridgeSessionStatus? PreviousStatus { get; }

    /// <summary>
    /// 构造会话状态变更事件参数
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="newStatus">新状态</param>
    /// <param name="previousStatus">前一状态，首次创建为 null</param>
    public BridgeSessionStateChangedEventArgs(
        SessionId sessionId,
        BridgeSessionStatus newStatus,
        BridgeSessionStatus? previousStatus) {
        SessionId = sessionId;
        NewStatus = newStatus;
        PreviousStatus = previousStatus;
    }
}
