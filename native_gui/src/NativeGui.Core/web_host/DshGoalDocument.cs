namespace JoinCode.Gui.WebHost;

/// <summary>目标落盘文档（~/.jcc/dsh_goals.json 条目）</summary>
internal sealed record DshGoalDocument {
    /// <summary>目标 ID</summary>
    public string Id { get; init; } = "";
    /// <summary>版本</summary>
    public int Revision { get; init; }
    /// <summary>目标描述</summary>
    public string Objective { get; init; } = "";
    /// <summary>阶段</summary>
    public string Phase { get; init; } = "active";
    /// <summary>武装状态</summary>
    public string Activation { get; init; } = "armed";
    /// <summary>已启动轮次</summary>
    public int RoundsStarted { get; init; }
    /// <summary>轮次上限</summary>
    public int MaxGoalRounds { get; init; }
    /// <summary>创建时间（Unix 毫秒）</summary>
    public long CreatedAt { get; init; }
    /// <summary>更新时间（Unix 毫秒）</summary>
    public long UpdatedAt { get; init; }
}
