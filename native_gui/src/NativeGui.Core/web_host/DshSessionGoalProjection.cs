namespace JoinCode.Gui.WebHost;

/// <summary>
/// 目标投影面（对齐 DSH <c>goal</c> 投影 wire）：有目标是 <c>{goal, roundsStarted, createdAt, updatedAt}</c>，
/// 无目标是 JSON <c>null</c>。前端 GoalDock 直接读 <c>projection.goal.phase</c>，
/// 写成 <c>{goal:null}</c> 会抛错并带崩整个 <c>conversation.input.dock</c> 槽位。
/// </summary>
internal sealed class DshSessionGoalProjection {
    /// <summary>当前目标（客户端可见字段）</summary>
    public DshGoalView Goal { get; set; } = new();
    /// <summary>已启动轮次</summary>
    public int RoundsStarted { get; set; }
    /// <summary>创建时间（Unix 毫秒）</summary>
    public long CreatedAt { get; set; }
    /// <summary>更新时间（Unix 毫秒）</summary>
    public long UpdatedAt { get; set; }
}
