namespace JoinCode.Abstractions.Mcp.Client;

/// <summary>
/// <see cref="IMcpClient"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// <para>消费方使用 <c>using var token = client.SubscribeNotificationReceived(handler);</c>，禁止直接 <c>+= / -=</c>。</para>
/// </summary>
public static class McpClientSubscriptions {

    /// <summary>订阅客户端通知事件。</summary>
    public static IDisposable SubscribeNotificationReceived(this IMcpClient client, EventHandler<McpNotificationReceivedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 IMcpClient 事件无法立即删除，由本类统一桥接 token
        client.NotificationReceived += handler;
        return new Unsubscriber(() => client.NotificationReceived -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅客户端连接丢失事件。</summary>
    public static IDisposable SubscribeConnectionLost(this IMcpClient client, EventHandler<McpConnectionLostEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        client.ConnectionLost += handler;
        return new Unsubscriber(() => client.ConnectionLost -= handler);
#pragma warning restore JCC9313
    }
}
