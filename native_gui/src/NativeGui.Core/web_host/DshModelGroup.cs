namespace JoinCode.Gui.WebHost;

/// <summary>供应商模型分组</summary>
internal sealed class DshModelGroup {
    /// <summary>供应商 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>显示名</summary>
    public string Name { get; set; } = "";
    /// <summary>模型清单</summary>
    public List<DshModelItem> Models { get; set; } = [];
}
