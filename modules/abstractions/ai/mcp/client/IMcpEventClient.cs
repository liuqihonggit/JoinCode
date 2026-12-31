namespace JoinCode.Abstractions.Mcp.Client;

/// <summary>MCP 事件条目（MCP Events 扩展，SEP-3415）— events/list 返回的事件名与描述。</summary>
/// <param name="Name">事件名。</param>
/// <param name="Description">事件说明。</param>
public sealed record McpEventInfo(string Name, string Description);

/// <summary>MCP 事件订阅回执 — 订阅标识、事件名与回调地址。</summary>
/// <param name="SubscriptionId">订阅标识（服务器返回）。</param>
/// <param name="EventName">订阅的事件名。</param>
/// <param name="Callback">webhook 回调地址。</param>
public sealed record McpEventSubscription(string SubscriptionId, string EventName, string Callback);

/// <summary>MCP 事件订阅客户端能力 — 列事件定义（events/list）与创建/续订 webhook 订阅（events/subscribe）。</summary>
public interface IMcpEventClient {
    /// <summary>列出服务器发布的事件（events/list）；服务器未实现事件扩展时返回失败。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>事件条目列表操作结果。</returns>
    Task<OperationResult<IReadOnlyList<McpEventInfo>>> ListEventsAsync(CancellationToken cancellationToken = default);

    /// <summary>创建或续订事件 webhook 订阅（events/subscribe）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="callbackTarget">webhook 回调地址。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>订阅回执操作结果。</returns>
    Task<OperationResult<McpEventSubscription?>> CreateEventSubscriptionAsync(string eventName, string callbackTarget, CancellationToken cancellationToken = default);
}
