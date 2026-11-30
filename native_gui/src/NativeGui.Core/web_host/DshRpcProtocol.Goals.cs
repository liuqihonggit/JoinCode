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
/// <summary>目标引用（CAS 句柄：id + 期望 revision）</summary>
internal sealed class DshGoalRef {
    /// <summary>目标 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>期望版本（须与当前一致否则 conflict）</summary>
    public int Revision { get; set; }
}
/// <summary>goals/get 参数（DSH 的 goals 命名空间是 agent 作用域，wire 字段为 agentId）</summary>
internal sealed class DshGoalsAgentArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
}
/// <summary>goals/pause|resume|complete|clear 共用参数（ref 由各方法携带）</summary>
internal sealed class DshGoalsRefArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>目标引用</summary>
    public DshGoalRef? Ref { get; set; }
}
/// <summary>goals/create 参数（DSH wire：{agentId, request}）</summary>
internal sealed class DshGoalsCreateArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>创建请求</summary>
    public DshGoalsCreateRequest? Request { get; set; }
}
/// <summary>目标创建请求（objective 必填，maxGoalRounds 可选）</summary>
internal sealed class DshGoalsCreateRequest {
    /// <summary>目标描述</summary>
    public string Objective { get; set; } = "";
    /// <summary>轮次上限（可选，默认 10）</summary>
    public int? MaxGoalRounds { get; set; }
}
/// <summary>goals/create 响应</summary>
internal sealed class DshGoalsCreateResult {
    /// <summary>新目标引用</summary>
    public DshGoalRef Ref { get; set; } = new();
}
/// <summary>goals/edit 参数（DSH web wire：{agentId, ref, request}，request 为 EditGoalRequest）</summary>
internal sealed class DshGoalsEditArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>目标引用（CAS）</summary>
    public DshGoalRef? Ref { get; set; }
    /// <summary>编辑请求</summary>
    public DshGoalChanges? Request { get; set; }
}
/// <summary>目标变更内容（均可选）</summary>
internal sealed class DshGoalChanges {
    /// <summary>新目标描述</summary>
    public string? Objective { get; set; }
    /// <summary>新轮次上限</summary>
    public int? MaxGoalRounds { get; set; }
}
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
/// <summary>goal/activation-changed 事件载荷（前端 $on 监听）</summary>
internal sealed class DshGoalActivationChanged {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>目标状态摘要</summary>
    public DshGoalActivation Goal { get; set; } = new();
}
/// <summary>目标激活状态摘要</summary>
internal sealed class DshGoalActivation {
    /// <summary>目标 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>版本</summary>
    public int Revision { get; set; }
    /// <summary>武装状态（armed/disarmed）</summary>
    public string Activation { get; set; } = "";
}
/// <summary>dsh_goals.json 根文档</summary>
internal sealed class DshGoalsDocument {
    /// <summary>会话 → 目标</summary>
    public Dictionary<string, DshGoalDocument> Goals { get; set; } = new(StringComparer.Ordinal);
}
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
