namespace JoinCode.Transport.Bridge;

/// <summary>
/// Bridge 传输契约事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// <para>消费方使用 <c>using var token = source.SubscribeXxx(handler);</c>，禁止直接 <c>+= / -=</c>。</para>
/// </summary>
public static class BridgeTransportSubscriptions {

    /// <summary>订阅连接状态变化。</summary>
    public static IDisposable SubscribeConnectionStateChanged(this IConnectionManager manager, EventHandler<StateChangedEventArgs<TransportConnectionState>> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 Bridge 契约事件无法立即删除，由本类统一桥接 token
        manager.ConnectionStateChanged += handler;
        return new Unsubscriber(() => manager.ConnectionStateChanged -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅正在重连事件。</summary>
    public static IDisposable SubscribeReconnecting(this IConnectionManager manager, EventHandler handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.Reconnecting += handler;
        return new Unsubscriber(() => manager.Reconnecting -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅重连成功事件。</summary>
    public static IDisposable SubscribeReconnected(this IConnectionManager manager, EventHandler handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.Reconnected += handler;
        return new Unsubscriber(() => manager.Reconnected -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅连接错误事件。</summary>
    public static IDisposable SubscribeErrorOccurred(this IConnectionManager manager, EventHandler<TransportErrorEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.ErrorOccurred += handler;
        return new Unsubscriber(() => manager.ErrorOccurred -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅传输管理器消息事件。</summary>
    public static IDisposable SubscribeMessageReceived(this ITransportManager manager, EventHandler<BridgeMessageReceivedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.MessageReceived += handler;
        return new Unsubscriber(() => manager.MessageReceived -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅传输管理器连接状态变化。</summary>
    public static IDisposable SubscribeConnectionStateChanged(this ITransportManager manager, EventHandler<StateChangedEventArgs<TransportConnectionState>> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.ConnectionStateChanged += handler;
        return new Unsubscriber(() => manager.ConnectionStateChanged -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅传输管理器错误事件。</summary>
    public static IDisposable SubscribeErrorOccurred(this ITransportManager manager, EventHandler<TransportErrorEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.ErrorOccurred += handler;
        return new Unsubscriber(() => manager.ErrorOccurred -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅传输管理器重连事件。</summary>
    public static IDisposable SubscribeReconnecting(this ITransportManager manager, EventHandler handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.Reconnecting += handler;
        return new Unsubscriber(() => manager.Reconnecting -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅传输管理器重连成功事件。</summary>
    public static IDisposable SubscribeReconnected(this ITransportManager manager, EventHandler handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.Reconnected += handler;
        return new Unsubscriber(() => manager.Reconnected -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅底层 Bridge 传输消息事件。</summary>
    public static IDisposable SubscribeMessageReceived(this IBridgeTransport transport, EventHandler<TransportMessageReceivedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        transport.MessageReceived += handler;
        return new Unsubscriber(() => transport.MessageReceived -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅底层 Bridge 传输错误事件。</summary>
    public static IDisposable SubscribeErrorOccurred(this IBridgeTransport transport, EventHandler<TransportErrorEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        transport.ErrorOccurred += handler;
        return new Unsubscriber(() => transport.ErrorOccurred -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅消息路由器消息事件。</summary>
    public static IDisposable SubscribeMessageReceived(this IMessageRouter router, EventHandler<StringMessageReceivedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        router.MessageReceived += handler;
        return new Unsubscriber(() => router.MessageReceived -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅批量刷出事件。</summary>
    public static IDisposable SubscribeBatchFlushed<T>(this IFlushGate<T> gate, EventHandler<BatchFlushedEventArgs<T>> handler) {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        gate.BatchFlushed += handler;
        return new Unsubscriber(() => gate.BatchFlushed -= handler);
#pragma warning restore JCC9313
    }
}
