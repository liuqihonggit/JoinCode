namespace JoinCode.Gui.WebHost;

/// <summary>tool-workflow/run-end 载荷（stopReason 值域 completed/cancelled/error）</summary>
internal sealed class DshWorkflowRunEndData {
    /// <summary>运行标识</summary>
    public string RunId { get; set; } = "";
    /// <summary>停止原因</summary>
    public string StopReason { get; set; } = "";
}
