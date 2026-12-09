namespace JoinCode.Gui.WebHost;

/// <summary>goal/activation-changed 事件载荷（前端 $on 监听）</summary>
internal sealed class DshGoalActivationChanged {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>目标状态摘要</summary>
    public DshGoalActivation Goal { get; set; } = new();
}
