namespace McpClient;

public abstract partial class McpClientBase {
    /// <summary>列出服务器发布的事件（MCP Events 扩展 events/list）；服务器未实现时返回失败。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>事件条目列表操作结果。</returns>
    public async Task<OperationResult<IReadOnlyList<McpEventInfo>>> ListEventsAsync(CancellationToken cancellationToken = default) {
        EnsureConnected();
        var request = new JsonRpcRequest {
            Id = GetNextRequestId(),
            Method = McpMethod.EventsList.ToValue()
        };

        try {
            var response = await SendRequestWithRetryAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Error != null)
                return OperationResult<IReadOnlyList<McpEventInfo>>.Fail(response.Error.Message);
            return OperationResult<IReadOnlyList<McpEventInfo>>.Ok(McpEvents.ParseList(response.Result));
        } catch (Exception ex) {
            _logger?.LogError(ex, "列出 MCP 服务器事件失败");
            return OperationResult<IReadOnlyList<McpEventInfo>>.Fail(ex.Message);
        }
    }

    /// <summary>创建或续订事件 webhook 订阅（MCP Events 扩展 events/subscribe）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="callbackTarget">webhook 回调地址。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>订阅回执操作结果。</returns>
    public async Task<OperationResult<McpEventSubscription?>> CreateEventSubscriptionAsync(
        string eventName,
        string callbackTarget,
        CancellationToken cancellationToken = default) {
        EnsureConnected();
        if (string.IsNullOrWhiteSpace(eventName))
            return OperationResult<McpEventSubscription?>.Fail("事件名不能为空");
        if (string.IsNullOrWhiteSpace(callbackTarget))
            return OperationResult<McpEventSubscription?>.Fail("订阅需要 webhook 回调地址");

        var request = new JsonRpcRequest {
            Id = GetNextRequestId(),
            Method = McpMethod.EventsSubscribe.ToValue(),
            Params = JsonSerializer.SerializeToElement(
                new Dictionary<string, JsonElement> {
                    ["event"] = JsonSerializer.SerializeToElement(eventName, McpClientJsonContext.Default.String),
                    ["callback"] = JsonSerializer.SerializeToElement(callbackTarget, McpClientJsonContext.Default.String)
                },
                McpJsonContext.Default.DictionaryStringJsonElement)
        };

        try {
            var response = await SendRequestWithRetryAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Error != null)
                return OperationResult<McpEventSubscription?>.Fail(response.Error.Message);
            var id = ReadSubscriptionId(response.Result);
            if (string.IsNullOrWhiteSpace(id))
                return OperationResult<McpEventSubscription?>.Fail("服务器未返回订阅标识");
            return OperationResult<McpEventSubscription?>.Ok(new McpEventSubscription(id, eventName, callbackTarget));
        } catch (Exception ex) {
            _logger?.LogError(ex, "订阅 MCP 服务器事件失败");
            return OperationResult<McpEventSubscription?>.Fail(ex.Message);
        }
    }

    private static string? ReadSubscriptionId(JsonElement? result) {
        if (result is not { ValueKind: JsonValueKind.Object } root)
            return null;
        if (root.TryGetProperty("subscriptionId", out var subscription) && subscription.ValueKind == JsonValueKind.String)
            return subscription.GetString();
        if (root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
            return id.GetString();
        return null;
    }
}
