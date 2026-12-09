namespace JoinCode.Gui.WebHost;

/// <summary>tool-workflow/run-start 载荷（子代理卡片创建，TASK058 B6）</summary>
internal sealed class DshWorkflowRunStartData {
    /// <summary>运行标识（宿主按轮合成 {sessionId}:{turn}:agents）</summary>
    public string RunId { get; set; } = "";
    /// <summary>运行名</summary>
    public string Name { get; set; } = "";
}
