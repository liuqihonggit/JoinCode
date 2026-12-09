namespace JoinCode.Gui.WebHost;

/// <summary>目标变更内容（均可选）</summary>
internal sealed class DshGoalChanges {
    /// <summary>新目标描述</summary>
    public string? Objective { get; set; }
    /// <summary>新轮次上限</summary>
    public int? MaxGoalRounds { get; set; }
}
