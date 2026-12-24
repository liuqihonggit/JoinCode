namespace Core.Goal;


// IGoalEngine 接口已移至 JoinCode.Abstractions.Interfaces.Scheduling

/// <summary>
/// 目标引擎 — 驱动目标循环（评估→续行→完成），支持单目标直接轮询与蜂群 DAG 执行
/// </summary>
public sealed partial class GoalEngine : IGoalEngine, IAgentRunner, IAsyncDisposable {
    private readonly GoalEngineDependencies _deps;
    private readonly GoalEngineRunState _run = new();
    // style-allow: unbounded — Actor 命令邮箱,命令处理器内部再投递命令时有界会自锁
    private readonly Channel<GoalEngineCommand> _commandChannel = Channel.CreateUnbounded<GoalEngineCommand>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    // style-allow: unbounded — Actor 命令邮箱,命令处理器内部再投递命令时有界会自锁



    /// <summary>当前目标状态，未启动时为 null</summary>
    public GoalState? CurrentState => _run.State;
    /// <summary>目标是否正在运行（状态为 Pursuing）</summary>
    public bool IsRunning => _run.State?.Status == GoalStatus.Pursuing;

    /// <summary>
    /// 设置会话隔离标识 — 由 CliSession 启动时调用，持久化按 {baseDir}/{sessionId}/{goalId}.json 隔离。
    /// </summary>
    public void SetSessionId(SessionId sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);
        _run.SessionId = sessionId;
    }

    /// <summary>
    /// 等待目标引擎循环退出（完成、预算耗尽、暂停、清除等）。
    /// </summary>
    public Task WaitForCompletionAsync(CancellationToken ct = default) {
        return _run.CompletionTcs?.Task ?? Task.CompletedTask;
    }

    /// <summary>
    /// IAgentRunner.RunAsync — 轻量启动入口，委托给完整 StartAsync（不传 constraints/tokenBudget）。
    /// 显式实现以避免与 IGoalEngine.StartAsync 签名冲突。
    /// </summary>
    Task<GoalState> IAgentRunner.RunAsync(string objective, string? systemPrompt, CancellationToken cancellationToken)
        => StartAsync(objective, systemPrompt: systemPrompt, cancellationToken: cancellationToken);

    /// <summary>
    /// 构造 GoalEngine — 注入聊天客户端、评估器及各类可选依赖
    /// </summary>
    /// <param name="kernel">聊天客户端</param>
    /// <param name="evaluator">目标评估器</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="loggerFactory">可选日志工厂，用于构建管道日志作用域</param>
    /// <param name="permissionManager">可选权限管理器</param>
    /// <param name="lifecycleMiddlewares">可选生命周期中间件集合</param>
    /// <param name="heartbeat">可选心跳服务</param>
    /// <param name="clock">可选时钟服务，缺省使用系统时钟</param>
    /// <param name="serviceProvider">可选服务提供器</param>
    /// <param name="stateStore">可选目标状态持久化存储</param>
    /// <param name="swarmPlanner">可选蜂群 DAG 规划器</param>
    public GoalEngine(
        IChatClient kernel,
        IGoalEvaluator evaluator,
        ILogger<GoalEngine>? logger = null,
        ILoggerFactory? loggerFactory = null,
        IToolPermissionManager? permissionManager = null,
        IEnumerable<IGoalLifecycleMiddleware>? lifecycleMiddlewares = null,
        IGoalHeartbeat? heartbeat = null,
        IClockService? clock = null,
        IServiceProvider? serviceProvider = null,
        IGoalStateStore? stateStore = null,
        IGoalSwarmPlanner? swarmPlanner = null) {
        MiddlewarePipeline<GoalLifecycleContext>? lifecyclePipeline = null;
        if (lifecycleMiddlewares is not null && loggerFactory is not null) {
            lifecyclePipeline = new PipelineBuilder<GoalLifecycleContext>()
                .WithLoggingScope(loggerFactory)
                .UseRange(lifecycleMiddlewares)
                .Build();
        } else if (lifecycleMiddlewares is not null) {
            lifecyclePipeline = new MiddlewarePipeline<GoalLifecycleContext>(lifecycleMiddlewares);
        }

        _deps = new GoalEngineDependencies {
            Kernel = kernel,
            Evaluator = evaluator,
            SwarmPlanner = swarmPlanner ?? new GoalSwarmPlanner(kernel),
            Heartbeat = heartbeat ?? throw new ArgumentNullException(nameof(heartbeat)),
            Logger = logger,
            Clock = clock ?? SystemClockService.Instance,
            ServiceProvider = serviceProvider,
            PermissionManager = permissionManager,
            LifecyclePipeline = lifecyclePipeline,
            StateStore = stateStore,
        };
        _deps.Heartbeat.RegisterCallback(OnHeartbeatAsync);
        _run.ConsumerTask = Task.Run(ConsumeCommandsAsync);
    }
}
