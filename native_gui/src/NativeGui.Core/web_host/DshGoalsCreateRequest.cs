namespace JoinCode.Gui.WebHost;

/// <summary>目标创建请求（objective 必填，maxGoalRounds 可选）</summary>
internal sealed class DshGoalsCreateRequest {
    /// <summary>目标描述</summary>
    public string Objective { get; set; } = "";
    /// <summary>轮次上限（可选，默认 10）</summary>
    public int? MaxGoalRounds { get; set; }
}
