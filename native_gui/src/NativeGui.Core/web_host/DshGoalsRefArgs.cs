namespace JoinCode.Gui.WebHost;

/// <summary>goals/pause|resume|complete|clear 共用参数（ref 由各方法携带）</summary>
internal sealed class DshGoalsRefArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>目标引用</summary>
    public DshGoalRef? Ref { get; set; }
}
