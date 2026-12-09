namespace JoinCode.Gui.WebHost;

/// <summary>sessionReferenceResolver/candidates 参数（agentId 由前端 scope 注入，query 为 @ 后的输入）</summary>
internal sealed class DshSessionReferenceCandidatesArgs {
    /// <summary>发起补全的会话（用于排除自身与判断同工作区）</summary>
    public string AgentId { get; set; } = "";
    /// <summary>用户已输入的查询词（空串表示列出全部）</summary>
    public string Query { get; set; } = "";
}
