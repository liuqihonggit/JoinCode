namespace JoinCode.Gui.WebHost;

/// <summary>dsh_goals.json 根文档</summary>
internal sealed class DshGoalsDocument {
    /// <summary>会话 → 目标</summary>
    public Dictionary<string, DshGoalDocument> Goals { get; set; } = new(StringComparer.Ordinal);
}
