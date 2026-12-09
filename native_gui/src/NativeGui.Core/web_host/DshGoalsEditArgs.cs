namespace JoinCode.Gui.WebHost;

/// <summary>goals/edit 参数（DSH web wire：{agentId, ref, request}，request 为 EditGoalRequest）</summary>
internal sealed class DshGoalsEditArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>目标引用（CAS）</summary>
    public DshGoalRef? Ref { get; set; }
    /// <summary>编辑请求</summary>
    public DshGoalChanges? Request { get; set; }
}
