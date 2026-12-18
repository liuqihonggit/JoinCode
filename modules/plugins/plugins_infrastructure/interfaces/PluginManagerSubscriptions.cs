namespace Core.Plugins;

/// <summary>
/// <see cref="IPluginManager"/> 生命周期事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// </summary>
public static class PluginManagerSubscriptions {

    /// <summary>订阅插件加载完成事件。</summary>
    public static IDisposable SubscribePluginLoaded(this IPluginManager manager, EventHandler<string> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：IPluginManager 对外事件暂保留，内部统一以 token 订阅
        manager.PluginLoaded += handler;
        return new Unsubscriber(() => manager.PluginLoaded -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅插件卸载开始事件。</summary>
    public static IDisposable SubscribePluginUnloading(this IPluginManager manager, EventHandler<string> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.PluginUnloading += handler;
        return new Unsubscriber(() => manager.PluginUnloading -= handler);
#pragma warning restore JCC9313
    }
}
