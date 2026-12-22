namespace Core.Goal;

/// <summary>目标引擎依赖 — 模型、评估器、心跳、权限、生命周期管道与状态存储的单一持有者。</summary>
internal sealed class GoalEngineDependencies {
    /// <summary>模型客户端。</summary>
    public required IChatClient Kernel { get; init; }
    /// <summary>目标评估器。</summary>
    public required IGoalEvaluator Evaluator { get; init; }
    /// <summary>蜂群 DAG 规划器。</summary>
    public required IGoalSwarmPlanner SwarmPlanner { get; init; }
    /// <summary>心跳。</summary>
    public required IGoalHeartbeat Heartbeat { get; init; }
    /// <summary>日志记录器。</summary>
    public required ILogger<GoalEngine>? Logger { get; init; }
    /// <summary>时钟服务。</summary>
    public required IClockService Clock { get; init; }
    /// <summary>服务提供者。</summary>
    public IServiceProvider? ServiceProvider { get; set; }
    /// <summary>图模板注册表。</summary>
    public IGoalGraphTemplateRegistry? TemplateRegistry { get; init; }
    /// <summary>工具权限管理器。</summary>
    public IToolPermissionManager? PermissionManager { get; init; }
    /// <summary>生命周期中间件管道。</summary>
    public MiddlewarePipeline<GoalLifecycleContext>? LifecyclePipeline { get; init; }
    /// <summary>目标状态存储。</summary>
    public IGoalStateStore? StateStore { get; init; }
}

/// <summary>目标引擎运行态 — 命令通道、执行状态、Graph、会话与释放标记的单一持有者。</summary>
internal sealed class GoalEngineRunState {
    /// <summary>命令消费任务。</summary>
    public Task? ConsumerTask { get; set; }
    /// <summary>当前目标状态（volatile）。</summary>
    public volatile GoalState? State;
    /// <summary>引擎取消源。</summary>
    public CancellationTokenSource? EngineCts { get; set; }
    /// <summary>引擎循环任务。</summary>
    public Task? EngineLoop { get; set; }
    /// <summary>目标计数器（Interlocked）。</summary>
    public int GoalCounter;
    /// <summary>保存的权限模式。</summary>
    public PermissionMode? SavedPermissionMode { get; set; }
    /// <summary>对话历史。</summary>
    public MessageList ChatHistory { get; } = new();
    /// <summary>完成源（volatile）。</summary>
    public volatile TaskCompletionSource? CompletionTcs;
    /// <summary>目标图（volatile）。</summary>
    public volatile GoalGraph? GoalGraph;
    /// <summary>图引擎（volatile）。</summary>
    public volatile GoalGraphEngine? GraphEngine;
    /// <summary>会话标识（volatile）。</summary>
    public volatile string? SessionId;
    /// <summary>释放标记（Interlocked）。</summary>
    public int Disposed;
    /// <summary>待注入下一轮的停滞告警文本（Interlocked 读写）。</summary>
    public string? PendingStagnationAlert;
}
