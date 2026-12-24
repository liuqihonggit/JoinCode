namespace JoinCode.Adapters;

/// <summary>会话控制器依赖 — 聊天服务、事件消费者、差异服务、服务提供者、时钟与主代理。</summary>
internal sealed class SessionControllerDeps {
    /// <summary>聊天服务。</summary>
    public required IChatService ChatService { get; init; }
    /// <summary>事件消费者。</summary>
    public required IEventConsumer Consumer { get; init; }
    /// <summary>轮次差异服务。</summary>
    public required TurnDiffService TurnDiffService { get; init; }
    /// <summary>服务提供者。</summary>
    public IServiceProvider? ServiceProvider { get; init; }
    /// <summary>时钟服务。</summary>
    public required IClockService Clock { get; init; }
    /// <summary>主代理（可空）。</summary>
    public AgentBase? MainAgent { get; init; }
    /// <summary>会话启动 Hook 状态。</summary>
    public required ISessionStartHookState SessionStartHookState { get; init; }
}

/// <summary>会话控制器运行态 — 输出/用量/轮次/成本/工具调用记录与回调。</summary>
internal sealed class SessionControllerRunState {
    /// <summary>是否有实质输出。</summary>
    public bool HasSubstantiveOutput { get; set; }
    /// <summary>最后 Done usage 快照。</summary>
    public TokenUsage? LastDoneUsage { get; set; }
    /// <summary>最后停止原因。</summary>
    public string? LastStopReason { get; set; }
    /// <summary>本回合 LLM 调用轮次。</summary>
    public int TotalTurns { get; set; }
    /// <summary>最后成本美元。</summary>
    public decimal LastCostUsd { get; set; }
    /// <summary>最后 API 耗时毫秒。</summary>
    public long LastApiDurationMs { get; set; }
    /// <summary>本回合工具调用记录。</summary>
    public List<(string ToolName, ToolCallId? CallId)> TurnToolCalls { get; } = [];
    /// <summary>Hook 执行事件回调。</summary>
    public Action<HookExecutionEvent>? HookEventHandler { get; set; }
    /// <summary>速率限制快照回调。</summary>
    public Action<RateLimitSnapshot>? RateLimitHandler { get; set; }
    /// <summary>API 超时已记录标记。</summary>
    public int ApiTimeoutLogged;
    /// <summary>是否已运行标记。</summary>
    public int Ran { get; set; }
}
