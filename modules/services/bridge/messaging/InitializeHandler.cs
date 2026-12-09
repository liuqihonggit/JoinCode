namespace Core.Bridge;

/// <summary>
/// 初始化处理器
/// 处理客户端初始化请求
/// </summary>
public sealed class InitializeHandler : IMessageHandler {
    /// <summary>消息类型: initialize</summary>
    public string MessageType => "initialize";

    /// <summary>
    /// 处理初始化请求 — 返回协议版本、服务器信息和能力声明
    /// </summary>
    /// <param name="message">Bridge 消息</param>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>初始化响应消息</returns>
    public Task<BridgeMessage> HandleAsync(BridgeMessage message, MessageHandlerContext context, CancellationToken cancellationToken = default) {
        context.Logger?.LogInformation("[InitializeHandler] 处理初始化请求");

        if (message is not InitializeRequest request) {
            return Task.FromResult<BridgeMessage>(new ErrorMessage {
                Code = -32600,
                Message = "Invalid initialize request"
            });
        }

        var response = new InitializeResponse {
            Id = request.Id,
            ProtocolVersion = "1.0",
            ServerInfo = new ServerInfo {
                Name = "Core.Bridge",
                Version = GetType().Assembly.GetName().Version?.ToString() ?? "1.0.0"
            },
            Capabilities = new ServerCapabilities {
                Tools = new ToolCapabilities { ListChanged = true },
                Skills = new SkillCapabilities { ListChanged = true }
            }
        };

        return Task.FromResult<BridgeMessage>(response);
    }
}
