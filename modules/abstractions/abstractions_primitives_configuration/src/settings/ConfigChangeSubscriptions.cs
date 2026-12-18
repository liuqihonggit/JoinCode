namespace JoinCode.Abstractions.Configuration.Settings;

/// <summary>
/// <see cref="IConfigChangeNotifier.ConfigChanged"/> 事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// <para>消费方使用 <c>using var token = notifier.SubscribeConfigChanged(handler);</c>，禁止直接 <c>+= / -=</c>。</para>
/// </summary>
public static class ConfigChangeSubscriptions {

    /// <summary>订阅配置变更事件。</summary>
    public static IDisposable SubscribeConfigChanged(this IConfigChangeNotifier notifier, EventHandler<ConfigChangeEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：旧 IConfigChangeNotifier 事件无法立即删除，由本类统一桥接 token
        notifier.ConfigChanged += handler;
        return new SubscriptionDisposable(() => notifier.ConfigChanged -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>轻量取消凭证 — 本项目为低层配置契约，不能反向引用 Abstractions.Primitives.Utils。</summary>
    private sealed class SubscriptionDisposable(Action unsubscribe) : IDisposable {
        private Action? _unsubscribe = unsubscribe;

        public void Dispose() {
            var action = System.Threading.Interlocked.Exchange(ref _unsubscribe, null);
            action?.Invoke();
        }
    }
}
