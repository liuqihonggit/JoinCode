namespace McpToolRegistry;

/// <summary>
/// <see cref="RemoteClientManager"/> 列表变更事件 → <see cref="IDisposable"/> 订阅凭证适配层（ADR 0219）。
/// </summary>
public static class RemoteClientManagerSubscriptions {

    /// <summary>订阅工具列表变更。</summary>
    public static IDisposable SubscribeToolsListChanged(this RemoteClientManager manager, EventHandler<ToolsListChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：RemoteClientManager 对外事件暂保留，内部统一以 token 订阅
        manager.ToolsListChanged += handler;
        return new Unsubscriber(() => manager.ToolsListChanged -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅资源列表变更。</summary>
    public static IDisposable SubscribeResourcesListChanged(this RemoteClientManager manager, EventHandler<ResourcesListChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.ResourcesListChanged += handler;
        return new Unsubscriber(() => manager.ResourcesListChanged -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅提示模板列表变更。</summary>
    public static IDisposable SubscribePromptsListChanged(this RemoteClientManager manager, EventHandler<PromptsListChangedEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.PromptsListChanged += handler;
        return new Unsubscriber(() => manager.PromptsListChanged -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>订阅引导完成通知。</summary>
    public static IDisposable SubscribeElicitationCompleteReceived(this RemoteClientManager manager, EventHandler<ElicitationCompleteEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        manager.ElicitationCompleteReceived += handler;
        return new Unsubscriber(() => manager.ElicitationCompleteReceived -= handler);
#pragma warning restore JCC9313
    }
}
