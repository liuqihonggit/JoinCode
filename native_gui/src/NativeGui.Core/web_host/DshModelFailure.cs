namespace JoinCode.Gui.WebHost;

/// <summary>模型目录读取失败项</summary>
internal sealed class DshModelFailure {
    /// <summary>供应商 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>显示名</summary>
    public string Name { get; set; } = "";
    /// <summary>失败原因</summary>
    public string Message { get; set; } = "";
}
