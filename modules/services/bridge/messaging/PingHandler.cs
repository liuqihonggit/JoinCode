namespace Core.Bridge;

/// <summary>
/// 心跳处理器
/// </summary>
public sealed class PingHandler : IMessageHandler {
    /// <summary>消息类型: ping</summary>
    public string MessageType => "ping";

    /// <summary>
    /// 处理心跳请求 — 返回 Pong 消息
    /// </summary>
    /// <param name="message">Bridge 消息</param>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>Pong 响应消息</returns>
    public Task<BridgeMessage> HandleAsync(BridgeMessage message, MessageHandlerContext context, CancellationToken cancellationToken = default) {
        return Task.FromResult<BridgeMessage>(new PongMessage {
            Id = message.Id
        });
    }
}
