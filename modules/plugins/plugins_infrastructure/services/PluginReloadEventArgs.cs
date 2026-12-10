namespace Core.Plugins;

/// <summary>
/// 插件重载事件参数 — 包含插件名称、路径和重载原因
/// </summary>
public sealed partial class PluginReloadEventArgs : EventArgs {
    /// <summary>插件名称</summary>
    public required string PluginName { get; init; }
    /// <summary>插件文件路径</summary>
    public required string PluginPath { get; init; }
    /// <summary>重载原因</summary>
    public required ReloadReason Reason { get; init; }
}
