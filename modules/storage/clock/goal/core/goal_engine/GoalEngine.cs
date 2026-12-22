namespace Core.Goal;


// IGoalEngine 接口已移至 JoinCode.Abstractions.Interfaces.Scheduling

/// <summary>
/// 目标引擎 — 驱动目标循环（评估→续行→完成），支持生命周期中间件管道与 Graph 模式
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
    /// <summary>是否已定义 Goal Graph（Graph 模式）</summary>
    public bool HasGraphDefinition => _run.GoalGraph is not null;

    /// <summary>
    /// 获取 Goal 进度快照 — 从 DAG 节点状态计算已完成/总数/当前执行节点名。
    /// 未构建 Graph 或未启动时返回 false。
    /// </summary>
    /// <param name="progress">进度快照；返回 false 时为 null</param>
    /// <returns>true 表示存在可读取的进度，false 表示未构建 Graph</returns>
    public bool TryGetGoalProgress([NotNullWhen(true)] out GoalProgress? progress) {
        progress = null;
        if (_run.GoalGraph is null) return false;
        var nodes = _run.GoalGraph.Dag.Nodes.Values.ToList();
        if (nodes.Count == 0) return false;
        var completed = nodes.Count(n => n.Payload.Status is GoalNodeStatus.Completed or GoalNodeStatus.Failed or GoalNodeStatus.Skipped);
        var running = nodes.FirstOrDefault(n => n.Payload.Status == GoalNodeStatus.Running);
        progress = new GoalProgress {
            CompletedNodes = completed,
            TotalNodes = nodes.Count,
            CurrentNodeName = running?.Payload.Name
        };
        return true;
    }

    /// <summary>
    /// 设置会话隔离标识 — 由 CliSession 启动时调用，持久化按 {baseDir}/{sessionId}/{goalId}.json 隔离。
    /// </summary>
    public void SetSessionId(string sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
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
    /// 设置 Graph 定义 — 由协调者 Agent 通过 goal_graph_define MCP 工具调用
    /// </summary>
    public void SetGraphDefinition(string nodesJson, string edgesJson, string startNodeId, string endNodeIds) {
        ArgumentNullException.ThrowIfNull(nodesJson);
        ArgumentNullException.ThrowIfNull(edgesJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(startNodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(endNodeIds);

        if (_run.GoalGraph is not null) {
            _deps.Logger?.LogWarning("[GoalEngine] Graph 已存在，忽略重复定义");
            return;
        }

        var serviceProvider = _deps.ServiceProvider
            ?? throw new InvalidOperationException("[GoalEngine] 缺少 IServiceProvider");
        _run.GraphEngine = CreateGraphEngine(serviceProvider);

        var (dag, nodeCount, edgeCount) = BuildGraphDag(nodesJson, edgesJson);

        var endSet = endNodeIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _run.GoalGraph = new GoalGraph {
            Name = _run.State?.Objective ?? "dynamic-graph",
            Dag = dag,
            StartNodeId = startNodeId,
            EndNodeIds = endSet.ToFrozenSet(StringComparer.Ordinal),
        };

        _deps.Logger?.LogInformation("[GoalEngine] 协调者定义了 Graph: {NodeCount}个节点, {EdgeCount}条边, Start={Start}",
            nodeCount, edgeCount, startNodeId);
    }

    private GoalGraphEngine CreateGraphEngine(IServiceProvider serviceProvider) =>
        new(
            _deps.Kernel,
            _deps.Evaluator,
            serviceProvider,
            logger: null,
            heartbeat: _deps.Heartbeat,
            clock: _deps.Clock);

    private (Dag<GoalNodePayload> Dag, int NodeCount, int EdgeCount) BuildGraphDag(string nodesJson, string edgesJson) {
        var dag = new Dag<GoalNodePayload>();

        var nodes = LlmJsonHelper.DeserializeValue(nodesJson, GraphDefineJsonContext.Default.GraphDefineNodeArray, out var nodesRepair, _deps.Logger)
            ?? throw new ArgumentException(FormatInvalidGraphError("nodes", nodesRepair));

        foreach (var node in nodes) {
            var nodeId = node.Id ?? throw new ArgumentException("Node id is required");
            dag.AddNode(new DagNode<GoalNodePayload> {
                Id = nodeId,
                Payload = new GoalNodePayload {
                    Kind = node.Kind?.ToLowerInvariant() switch {
                        "function" => GoalNodeKind.Function,
                        "join" => GoalNodeKind.Join,
                        _ => GoalNodeKind.Agent,
                    },
                    Name = node.Name ?? nodeId,
                    Role = AgentRole.Executor,
                    SystemPrompt = node.SystemPrompt,
                    Instruction = node.Instruction,
                    FreshContext = node.FreshContext,
                },
            });
        }

        var edges = LlmJsonHelper.DeserializeValue(edgesJson, GraphDefineJsonContext.Default.GraphDefineEdgeArray, out var edgesRepair, _deps.Logger)
            ?? throw new ArgumentException(FormatInvalidGraphError("edges", edgesRepair));

        foreach (var edge in edges) {
            var fromId = edge.FromId ?? throw new ArgumentException("Edge fromId is required");
            var toId = edge.ToId ?? throw new ArgumentException("Edge toId is required");
            var edgeId = edge.Id ?? $"e-{fromId}-{toId}";

            var result = dag.TryAddEdge(new DagEdge {
                Id = edgeId,
                FromId = fromId,
                ToId = toId,
                Label = edge.Label ?? string.Empty,
            });

            if (!result.Success && edge.Label?.Length > 0) {
                if (dag.Nodes.TryGetValue(toId, out var targetNode)) {
                    targetNode.InEdgeIds.Remove(edgeId);
                }
            }
        }

        return (dag, nodes.Length, edges.Length);
    }

    /// <summary>
    /// 将 Graph JSON 解析失败信息连同修复/宽容明细组装为精确错误消息，供 MCP 工具结果回喂 LLM。
    /// </summary>
    private static string FormatInvalidGraphError(string kind, string? repairHint) {
        var message = $"Invalid {kind} JSON";
        if (!string.IsNullOrEmpty(repairHint))
            message = $"{message}: {repairHint}";
        return message;
    }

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
