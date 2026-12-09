namespace JoinCode.Gui.WebHost;

/// <summary>fileReferences/list 参数（平铺 wire：agentId + query）</summary>
internal sealed class DshFileReferencesListArgs {
    /// <summary>会话 ID（解析工作目录根）</summary>
    public string AgentId { get; set; } = "";
    /// <summary>@ 后面的查询文本</summary>
    public string? Query { get; set; } = "";
}
