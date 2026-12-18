namespace McpProtocol;

/// <summary>
/// <see cref="McpServer.NotificationReceived"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// </summary>
public static class McpServerSubscriptions {

    /// <summary>订阅服务端通知事件。</summary>
    public static IDisposable SubscribeNotificationReceived(this McpServer server, EventHandler<McpServerNotificationEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 McpServer 事件无法立即删除，由本类统一桥接 token
        server.NotificationReceived += handler;
        return new Unsubscriber(() => server.NotificationReceived -= handler);
#pragma warning restore JCC9313
    }
}
