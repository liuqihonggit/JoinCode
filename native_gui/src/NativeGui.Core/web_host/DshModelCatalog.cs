namespace JoinCode.Gui.WebHost;

/// <summary>模型目录</summary>
internal sealed class DshModelCatalog {
    /// <summary>默认选择</summary>
    public DshModelChoice Default { get; set; } = new();
    /// <summary>可路由供应商</summary>
    public List<string> RoutableProviders { get; set; } = [];
    /// <summary>供应商分组</summary>
    public List<DshModelGroup> Groups { get; set; } = [];
    /// <summary>读取失败的供应商（协议必需，缺失会让前端解码失败）</summary>
    public List<DshModelFailure> Failures { get; set; } = [];
}
