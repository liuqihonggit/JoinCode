namespace Core.Bridge;

/// <summary>
/// Bridge 客户端状态
/// </summary>
public partial class BridgeClientState {
    /// <summary>是否正在运行</summary>
    public bool IsRunning { get; init; }
    /// <summary>传输连接状态</summary>
    public TransportConnectionState ConnectionState { get; init; }
    /// <summary>累计接收消息数</summary>
    public long TotalMessagesReceived { get; init; }
    /// <summary>累计处理消息数</summary>
    public long TotalMessagesProcessed { get; init; }
    /// <summary>累计过滤 Echo 消息数</summary>
    public long TotalEchoFiltered { get; init; }
    /// <summary>累计过滤重复消息数</summary>
    public long TotalDuplicatesFiltered { get; init; }
    /// <summary>运行时长</summary>
    public TimeSpan Uptime { get; init; }
    /// <summary>是否持有 JWT Token</summary>
    public bool HasJwtToken { get; init; }
    /// <summary>是否有活跃会话</summary>
    public bool HasActiveSession { get; init; }

    /// <summary>
    /// 返回状态摘要字符串
    /// </summary>
    /// <returns>状态摘要</returns>
    public override string ToString() {
        return $"BridgeClientState[Running={IsRunning}, Connection={ConnectionState}, " +
               $"Received={TotalMessagesReceived}, Processed={TotalMessagesProcessed}, " +
               $"EchoFiltered={TotalEchoFiltered}, DuplicatesFiltered={TotalDuplicatesFiltered}, " +
               $"Uptime={Uptime}]";
    }
}
