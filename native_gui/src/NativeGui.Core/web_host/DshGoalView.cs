namespace JoinCode.Gui.WebHost;

/// <summary>目标视图（DSH wire 只带客户端需要的字段；activation 是进程内激活态，走 goal/activation-changed）</summary>
internal sealed class DshGoalView {
    /// <summary>目标 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>版本（CAS 用）</summary>
    public int Revision { get; set; }
    /// <summary>目标描述</summary>
    public string Objective { get; set; } = "";
    /// <summary>阶段（active/paused/complete）</summary>
    public string Phase { get; set; } = "active";
    /// <summary>轮次上限</summary>
    public int MaxGoalRounds { get; set; }
}
