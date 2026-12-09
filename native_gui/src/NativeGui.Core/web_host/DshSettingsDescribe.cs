namespace JoinCode.Gui.WebHost;

/// <summary>设置描述</summary>
internal sealed class DshSettingsDescribe {
    /// <summary>是否可写</summary>
    public bool Writable { get; set; }
    /// <summary>是否有文档</summary>
    public bool HasDocument { get; set; }
    /// <summary>命名空间视图列表</summary>
    public List<DshSettingsNamespaceView> Namespaces { get; set; } = [];
}
