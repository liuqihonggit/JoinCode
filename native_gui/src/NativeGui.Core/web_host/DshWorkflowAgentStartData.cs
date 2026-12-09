namespace JoinCode.Gui.WebHost;

/// <summary>tool-workflow/agent-start 载荷（成员加入）</summary>
internal sealed class DshWorkflowAgentStartData {
    /// <summary>运行标识</summary>
    public string RunId { get; set; } = "";
    /// <summary>轮内成员序号（start/end 配对键）</summary>
    public int Seq { get; set; }
    /// <summary>显示名</summary>
    public string Label { get; set; } = "";
    /// <summary>子代理会话 ID</summary>
    public string ChildId { get; set; } = "";
}
