namespace McpClient.Transports;

/// <summary>
/// MCP 传输事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// <para>消费方使用 <c>using var token = transport.SubscribeMessageReceived(handler);</c>，禁止直接 <c>+= / -=</c>。</para>
/// </summary>
public static class McpTransportSubscriptions {

    /// <summary>订阅传输消息接收事件。</summary>
    public static IDisposable SubscribeMessageReceived(this IMcpTransport transport, EventHandler<McpMessageReceivedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 IMcpTransport 事件无法立即删除，由本类统一桥接 token
        transport.MessageReceived += handler;
        return new Unsubscriber(() => transport.MessageReceived -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅传输错误事件。</summary>
    public static IDisposable SubscribeErrorOccurred(this IMcpTransport transport, EventHandler<McpTransportErrorEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        transport.ErrorOccurred += handler;
        return new Unsubscriber(() => transport.ErrorOccurred -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅客户端降级链切换事件。</summary>
    public static IDisposable SubscribeFallbackOccurred(this McpTransportFallbackChain chain, EventHandler<TransportFallbackEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        chain.FallbackOccurred += handler;
        return new Unsubscriber(() => chain.FallbackOccurred -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅服务端降级链切换事件。</summary>
    public static IDisposable SubscribeFallbackOccurred(this McpServerTransportFallbackChain chain, EventHandler<TransportFallbackEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        chain.FallbackOccurred += handler;
        return new Unsubscriber(() => chain.FallbackOccurred -= handler);
#pragma warning restore JCC9313
    }
}
