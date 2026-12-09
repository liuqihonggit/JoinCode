namespace Core.Bridge;

/// <summary>
/// 工具列表处理器
/// 返回可用的工具列表
/// </summary>
public sealed class ToolsListHandler : IMessageHandler {
    /// <summary>消息类型: tools/list</summary>
    public string MessageType => "tools/list";

    /// <summary>
    /// 处理工具列表请求 — 从 ToolRegistry 获取所有工具并返回定义列表
    /// </summary>
    /// <param name="message">Bridge 消息</param>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具列表响应消息</returns>
    public async Task<BridgeMessage> HandleAsync(BridgeMessage message, MessageHandlerContext context, CancellationToken cancellationToken = default) {
        context.Logger?.LogInformation("[ToolsListHandler] 处理工具列表请求");

        var tools = context.ToolRegistry != null
            ? (await context.ToolRegistry.GetAllToolsAsync(cancellationToken).ConfigureAwait(false)).Values
                .Select(tool => new BridgeToolDefinition {
                    Name = tool.Name,
                    Description = tool.Description,
                    InputSchema = ConvertToJsonElement(tool.InputSchema)
                })
                .ToList()
            : [];

        var response = new ToolsListResponse {
            Id = message.Id,
            Tools = tools
        };

        context.Logger?.LogDebug("[ToolsListHandler] 返回 {Count} 个工具", tools.Count);
        return response;
    }

    private static JsonElement ConvertToJsonElement(ToolSchema schema) {
        return JsonSerializer.SerializeToElement(schema, BridgeJsonContext.Default.ToolSchema);
    }
}
