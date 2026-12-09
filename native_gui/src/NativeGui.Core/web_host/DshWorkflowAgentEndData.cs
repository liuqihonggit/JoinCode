namespace JoinCode.Gui.WebHost;

/// <summary>tool-workflow/agent-end 载荷（成员定格；outcome 值域 completed/cancelled/failed）</summary>
internal sealed class DshWorkflowAgentEndData {
    /// <summary>运行标识</summary>
    public string RunId { get; set; } = "";
    /// <summary>轮内成员序号</summary>
    public int Seq { get; set; }
    /// <summary>结果</summary>
    public string Outcome { get; set; } = "";
}
