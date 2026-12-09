namespace JoinCode.Gui.WebHost;

/// <summary>pluginManager/registries 结果（本部署无注册表配置，三项均为空）</summary>
internal sealed class DshPluginRegistriesView {
    /// <summary>主注册表地址（无配置时为 null）</summary>
    public string? Registry { get; set; }
    /// <summary>回退注册表（无配置时为空）</summary>
    public List<string> FallbackRegistries { get; set; } = [];
    /// <summary>解析后的注册表（无配置时为 null）</summary>
    public string? Resolved { get; set; }
}
