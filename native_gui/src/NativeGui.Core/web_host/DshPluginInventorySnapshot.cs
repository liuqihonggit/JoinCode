namespace JoinCode.Gui.WebHost;

/// <summary>
/// 插件清单（TASK066 C7）：宿主以静态内置插件启动，没有可写的 profile，
/// <see cref="ManagementAvailable"/> 恒为 false。前端据此显示「本部署没有可管理的 profile」，
/// 而不是把未实现方法当成网络故障。
/// </summary>
internal sealed class DshPluginInventorySnapshot {
    /// <summary>是否支持安装/启停插件（本宿主恒为 false）</summary>
    public bool ManagementAvailable { get; set; }
    /// <summary>已安装插件条目（无 profile 时为空表）</summary>
    public List<DshPluginInventoryEntry> Entries { get; set; } = [];
}
