namespace JoinCode.Gui.WebHost;

/// <summary>session/selectModel 响应 — 回显实际选中的模型</summary>
internal sealed class DshSessionSelectModelResult {
    /// <summary>选中的模型</summary>
    public DshModelChoice Selected { get; set; } = new();
}
