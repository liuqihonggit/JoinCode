namespace Core.Bridge;

/// <summary>
/// 工具调用处理器
/// 执行指定的工具
/// </summary>
public sealed class ToolsCallHandler : IMessageHandler {
    /// <summary>消息类型: tools/call</summary>
    public string MessageType => "tools/call";

    /// <summary>
    /// 处理工具调用请求 — 从 ToolRegistry 查找并执行指定工具
    /// </summary>
    /// <param name="message">Bridge 消息</param>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具调用响应消息</returns>
    public async Task<BridgeMessage> HandleAsync(BridgeMessage message, MessageHandlerContext context, CancellationToken cancellationToken = default) {
        context.Logger?.LogInformation("[ToolsCallHandler] 处理工具调用请求");

        if (message is not ToolsCallRequest request) {
            return new ErrorMessage {
                Code = -32600,
                Message = "Invalid tools/call request"
            };
        }

        if (context.ToolRegistry == null) {
            return new ErrorMessage {
                Code = -32603,
                Message = "Tool registry not available"
            };
        }

        try {
            // 协议 DTO 保持字符串；进入本地注册表前显式转 ToolName，非法名按「工具不存在」响应并保留原名称文本，不抛异常。
            if (!ToolName.TryParse(request.ToolName, out var toolName)) {
                return new ToolsCallResponse {
                    Id = MessageId.New(),
                    ToolCallId = ToolCallId.From(request.Id.Value),
                    Success = false,
                    Error = $"Tool not found: {request.ToolName}"
                };
            }
            var handler = await context.ToolRegistry.GetToolAsync(toolName, cancellationToken).ConfigureAwait(false);
            if (handler == null) {
                return new ToolsCallResponse {
                    Id = MessageId.New(),
                    ToolCallId = ToolCallId.From(request.Id.Value),
                    Success = false,
                    Error = $"Tool not found: {request.ToolName}"
                };
            }

            var arguments = request.Arguments ?? new Dictionary<string, JsonElement>();
            var result = await handler.ExecuteAsync(arguments, cancellationToken).ConfigureAwait(false);

            return new ToolsCallResponse {
                Id = MessageId.New(),
                ToolCallId = ToolCallId.From(request.Id.Value),
                Success = result.Content?.Any(c => c.Type == ToolContentType.Error) != true,
                Result = result.Content != null ? JsonSerializer.SerializeToElement(result.Content, BridgeJsonContext.Default.ListToolContent) : null,
                Error = result.Content?.FirstOrDefault(c => c.Type == ToolContentType.Error)?.Text
            };
        } catch (Exception ex) {
            context.Logger?.LogError(ex, "[ToolsCallHandler] 工具调用失败: {ToolName}", request.ToolName);
            return new ToolsCallResponse {
                Id = MessageId.New(),
                ToolCallId = ToolCallId.From(request.Id.Value),
                Success = false,
                Error = ex.Message
            };
        }
    }
}
