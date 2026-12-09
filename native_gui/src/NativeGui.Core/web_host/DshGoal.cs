namespace JoinCode.Gui.WebHost;

/// <summary>goals/get 响应（无目标时 null）</summary>
internal sealed class DshGoal {
    /// <summary>目标 ID（GUID）</summary>
    public string Id { get; set; } = "";
    /// <summary>版本（每次变更 +1，CAS 用）</summary>
    public int Revision { get; set; }
    /// <summary>目标描述</summary>
    public string Objective { get; set; } = "";
    /// <summary>阶段（active/paused/complete）</summary>
    public string Phase { get; set; } = "active";
    /// <summary>武装状态（armed=驱动轮次；disarmed=暂停驱动）</summary>
    public string Activation { get; set; } = "armed";
    /// <summary>已启动轮次（prompt 受理递增）</summary>
    public int RoundsStarted { get; set; }
    /// <summary>轮次上限</summary>
    public int MaxGoalRounds { get; set; }
    /// <summary>创建时间（Unix 毫秒）</summary>
    public long CreatedAt { get; set; }
    /// <summary>更新时间（Unix 毫秒）</summary>
    public long UpdatedAt { get; set; }
}
