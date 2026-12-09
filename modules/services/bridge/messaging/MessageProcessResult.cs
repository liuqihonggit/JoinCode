namespace Core.Bridge;

/// <summary>
/// 消息处理结果
/// </summary>
public sealed class MessageProcessResult {
    /// <summary>是否处理成功</summary>
    public bool Success { get; init; }
    /// <summary>响应消息</summary>
    public BridgeMessage? Response { get; init; }
    /// <summary>错误信息</summary>
    public string? Error { get; init; }
    /// <summary>处理耗时（毫秒）</summary>
    public long ProcessingTimeMs { get; init; }
}
