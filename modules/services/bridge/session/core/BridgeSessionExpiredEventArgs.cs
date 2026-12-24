namespace Core.Bridge;

/// <summary>
/// 会话过期事件参数
/// </summary>
public sealed class BridgeSessionExpiredEventArgs : EventArgs {
    /// <summary>会话标识</summary>
    public SessionId SessionId { get; }
    /// <summary>客户端标识</summary>
    public ClientId ClientId { get; }

    /// <summary>
    /// 构造会话过期事件参数
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="clientId">客户端标识</param>
    public BridgeSessionExpiredEventArgs(SessionId sessionId, ClientId clientId) {
        SessionId = sessionId;
        ClientId = clientId;
    }
}
