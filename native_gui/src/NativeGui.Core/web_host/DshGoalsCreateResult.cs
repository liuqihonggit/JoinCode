namespace JoinCode.Gui.WebHost;

/// <summary>goals/create 响应</summary>
internal sealed class DshGoalsCreateResult {
    /// <summary>新目标引用</summary>
    public DshGoalRef Ref { get; set; } = new();
}
