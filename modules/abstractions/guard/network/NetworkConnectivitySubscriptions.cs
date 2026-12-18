namespace JoinCode.Abstractions.Network;

/// <summary>
/// <see cref="INetworkConnectivityService.StateChanged"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// <para>消费方使用 <c>using var token = service.SubscribeStateChanged(handler);</c>，禁止直接 <c>+= / -=</c>。</para>
/// </summary>
public static class NetworkConnectivitySubscriptions {

    /// <summary>订阅网络状态变化事件。</summary>
    public static IDisposable SubscribeStateChanged(this INetworkConnectivityService service, EventHandler<NetworkConnectivityChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 INetworkConnectivityService 事件无法立即删除，由本类统一桥接 token
        service.StateChanged += handler;
        return new Unsubscriber(() => service.StateChanged -= handler);
#pragma warning restore JCC9313
    }
}
