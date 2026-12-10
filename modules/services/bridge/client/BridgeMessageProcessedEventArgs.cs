namespace Core.Bridge;

/// <summary>
/// 消息处理完成事件参数
/// </summary>
public partial class BridgeMessageProcessedEventArgs : EventArgs {
    /// <summary>原始消息</summary>
    public BridgeMessage Message { get; }
    /// <summary>响应消息，无响应为 null</summary>
    public BridgeMessage? Response { get; }
    /// <summary>处理耗时（毫秒）</summary>
    public long ProcessingTimeMs { get; }

    /// <summary>
    /// 构造消息处理完成事件参数
    /// </summary>
    /// <param name="message">原始消息</param>
    /// <param name="response">响应消息，无响应为 null</param>
    /// <param name="processingTimeMs">处理耗时（毫秒）</param>
    public BridgeMessageProcessedEventArgs(BridgeMessage message, BridgeMessage? response, long processingTimeMs) {
        Message = message;
        Response = response;
        ProcessingTimeMs = processingTimeMs;
    }
}
