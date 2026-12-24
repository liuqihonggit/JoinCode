namespace JoinCode.Cli;

/// <summary>CLI 会话依赖 — 代码/计划/工具/文件系统/可选服务/命令注册/时钟/日志的单一持有者。</summary>
internal sealed class CliSessionDependencies {
    /// <summary>代码服务。</summary>
    public required ICodeService CodeService { get; init; }
    /// <summary>计划服务。</summary>
    public required IPlanService PlanService { get; init; }
    /// <summary>工具注册表。</summary>
    public required IToolRegistry ToolRegistry { get; init; }
    /// <summary>文件系统。</summary>
    public required IFileSystem Fs { get; init; }
    /// <summary>可选引擎服务上下文。</summary>
    public required EngineServiceContext? OptionalServices { get; init; }
    /// <summary>命令注册表。</summary>
    public required ChatCommandRegistry CommandRegistry { get; init; }
    /// <summary>轮次差异服务。</summary>
    public required TurnDiffService TurnDiffService { get; init; }
    /// <summary>时钟服务。</summary>
    public required IClockService Clock { get; init; }
    /// <summary>日志记录器。</summary>
    public required ILogger<CliSession>? Logger { get; init; }
}

/// <summary>CLI 会话运行态 — 会话实体/ObjectId/ID、启动时间与后台取消源。</summary>
internal sealed class CliSessionRuntime {
    /// <summary>会话启动时间。</summary>
    public required DateTime SessionStartedAt { get; init; }
    /// <summary>会话实体。</summary>
    public required Session SessionEntity { get; init; }
    /// <summary>会话 ObjectId。</summary>
    public required ObjectId SessionObjectId { get; init; }
    /// <summary>会话 ID（可被覆盖以恢复原会话）。</summary>
    public required SessionId SessionId { get; set; }
    /// <summary>宿主级后台取消源。</summary>
    public CancellationTokenSource BackgroundCts { get; } = new();
}
