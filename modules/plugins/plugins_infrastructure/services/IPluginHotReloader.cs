namespace Core.Plugins;

/// <summary>
/// 插件热重载服务接口 — 监控插件目录变更，自动卸载并重新加载插件
/// </summary>
public interface IPluginHotReloader : IAsyncDisposable {
    /// <summary>启动对指定插件目录的监控</summary>
    Task StartWatchingAsync(string pluginDirectory, CancellationToken ct = default);
    /// <summary>停止监控</summary>
    Task StopWatchingAsync(CancellationToken ct = default);
    /// <summary>是否正在监控</summary>
    bool IsWatching { get; }
    /// <summary>插件重载开始事件</summary>
    event EventHandler<PluginReloadEventArgs>? PluginReloading;
    /// <summary>插件重载完成事件</summary>
    event EventHandler<PluginReloadEventArgs>? PluginReloaded;
}
