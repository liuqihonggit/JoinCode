namespace JoinCode.Gui.WebHost;

/// <summary>goals/create 参数（DSH wire：{agentId, request}）</summary>
internal sealed class DshGoalsCreateArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>创建请求</summary>
    public DshGoalsCreateRequest? Request { get; set; }
}
