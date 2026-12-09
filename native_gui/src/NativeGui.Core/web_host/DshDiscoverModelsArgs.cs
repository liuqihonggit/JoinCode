namespace JoinCode.Gui.WebHost;

/// <summary>llm/discoverModels 参数</summary>
internal sealed class DshDiscoverModelsArgs {
    /// <summary>来源设置命名空间（前端原样回传；宿主按供应商路由推导密钥）</summary>
    public string SettingsNs { get; set; } = "";
    /// <summary>发现请求体</summary>
    public DshModelDiscoveryRequest Request { get; set; } = new();
}
