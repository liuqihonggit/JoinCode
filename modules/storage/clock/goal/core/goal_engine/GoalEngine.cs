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
        _run.GraphEngine = new GoalGraphEngine(
            _deps.Kernel,
            _deps.Evaluator,
            serviceProvider,
            logger: null,
            heartbeat: _deps.Heartbeat,
            clock: _deps.Clock);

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

        var endSet = endNodeIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _run.GoalGraph = new GoalGraph {
            Name = _run.State?.Objective ?? "dynamic-graph",
            Dag = dag,
            StartNodeId = startNodeId,
            EndNodeIds = endSet.ToFrozenSet(StringComparer.Ordinal),
        };

        _deps.Logger?.LogInformation("[GoalEngine] 协调者定义了 Graph: {NodeCount}个节点, {EdgeCount}条边, Start={Start}",
            nodes.Length, edges.Length, startNodeId);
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
        IGoalStateStore? stateStore = null) {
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

    /// <summary>
    /// 异步启动目标 — 设置状态为 Pursuing 并进入目标循环
    /// </summary>
    /// <param name="objective">目标描述</param>
    /// <param name="constraints">约束条件列表，可选</param>
    /// <param name="tokenBudget">Token 预算上限，可选</param>
    /// <param name="systemPrompt">系统提示词，可选</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>初始目标状态</returns>
    public async Task<GoalState> StartAsync(
        string objective,
        List<string>? constraints = null,
        int? tokenBudget = null,
        string? systemPrompt = null,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(objective);
        var cmd = new StartCmd {
            Objective = objective,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget,
            SystemPrompt = systemPrompt,
            CancellationToken = cancellationToken,
        };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        var reply = await cmd.Reply.Task.ConfigureAwait(false);
        return reply is GoalState state ? state : throw new InvalidOperationException("StartAsync reply was not a GoalState");
    }

    private void BuildDefaultGraphIfAbsent(string objective, int? tokenBudget) {
        if (_run.GoalGraph is not null && _run.GraphEngine is not null)
            return;

        ArgumentNullException.ThrowIfNull(_deps.ServiceProvider);

        _run.GraphEngine = new GoalGraphEngine(
            _deps.Kernel,
            _deps.Evaluator,
            _deps.ServiceProvider,
            logger: null,
            heartbeat: _deps.Heartbeat,
            clock: _deps.Clock);

        if (_deps.TemplateRegistry is not null && _deps.TemplateRegistry.TryFindMatch(objective, out var template)) {
            _run.GoalGraph = template.BuildGraph(_run.GraphEngine, objective);
            _deps.Logger?.LogInformation("[GoalEngine] 匹配到 Graph 模板: {TemplateName} → {GraphName}", template.Name, _run.GoalGraph.Name);
            return;
        }

        var dag = new Dag<GoalNodePayload>();

        dag.AddNode(new DagNode<GoalNodePayload> {
            Id = "agent",
            Payload = new GoalNodePayload {
                Kind = GoalNodeKind.Agent,
                Name = AgentRole.Executor.ToValue(),
                Role = AgentRole.Executor,
                Instruction = objective,
                TokenBudget = tokenBudget,
            },
        });

        dag.AddNode(new DagNode<GoalNodePayload> {
            Id = "reviewer",
            Payload = new GoalNodePayload {
                Kind = GoalNodeKind.Agent,
                Name = "reviewer",
                Role = AgentRole.Coordinator,
                SystemPrompt = "You are an independent reviewer. Evaluate the following work output objectively. You must determine if the task was completed successfully. Reply with PASS if the work meets the requirements, or FAIL with specific issues if it does not. Do not assume context you were not given — judge only by what you see.",
                Instruction = "Review the following work output and determine if it successfully completes the task. Be objective and thorough.",
                FreshContext = true,
                TokenBudget = tokenBudget.HasValue ? tokenBudget.Value / 4 : null,
            },
        });

        dag.AddEdge(new DagEdge { Id = "e-agent-reviewer", FromId = "agent", ToId = "reviewer" });

        const string backEdgeId = "e-reviewer-agent";
        dag.TryAddEdge(new DagEdge { Id = backEdgeId, FromId = "reviewer", ToId = "agent", Label = "FAIL" });
        dag.Nodes["agent"].InEdgeIds.Remove(backEdgeId);

        _run.GoalGraph = new GoalGraph {
            Name = objective,
            Dag = dag,
            StartNodeId = "agent",
            EndNodeIds = FrozenSet.Create("reviewer"),
        };

        _deps.Logger?.LogInformation("[GoalEngine] 自动构建 agent→reviewer Graph: {Objective}", objective);
    }

    private async Task<GoalState> StartViaPipelineAsync(
        string objective,
        List<string>? constraints,
        int? tokenBudget,
        string? systemPrompt,
        CancellationToken cancellationToken) {

        if (_run.State != null && _run.State.Status == GoalStatus.Pursuing) {
            throw new InvalidOperationException(L.T(StringKey.GoalEngineAlreadyRunning));
        }

        var goalId = GenerateGoalId();
        _run.State = new GoalState {
            GoalId = goalId,
            Objective = objective,
            Status = GoalStatus.Pursuing,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget
        };

        _run.ChatHistory.Clear();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            _run.ChatHistory.AddSystemMessage(systemPrompt);
        _run.ChatHistory.AddUserMessage(objective);


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Start,
            Objective = objective,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget,
            CancellationToken = cancellationToken,
            State = _run.State,
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is null) {
            return _run.State;
        }

        await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        await RegisterMainAgentAsync(_run.State.GoalId, objective, tokenBudget).ConfigureAwait(false);

        if (ctx.ShouldStartEngineLoop) {
            _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineStarting),
                _run.State.GoalId, objective, tokenBudget?.ToString() ?? L.T(StringKey.GoalEngineBudgetUnlimited));

            _run.EngineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));
        }

        return SnapshotOf(_run.State);
    }

    /// <summary>创建 GoalState 快照 — 避免后台 RunGoalLoopAsync 并发修改 _run.State.Status 导致调用方读到竞态值</summary>
    private static GoalState SnapshotOf(GoalState s) => new() {
        GoalId = s.GoalId, Objective = s.Objective, Status = s.Status,
        Constraints = s.Constraints, TokenBudget = s.TokenBudget, TurnBudget = s.TurnBudget,
        TokensUsed = s.TokensUsed, TurnsCompleted = s.TurnsCompleted, CreatedAt = s.CreatedAt,
        PausedAt = s.PausedAt, AchievedAt = s.AchievedAt, LastEvaluation = s.LastEvaluation,
        StagnationAlertedAt = s.StagnationAlertedAt, SessionId = s.SessionId, PersistedHistory = s.PersistedHistory,
    };

    private async Task<GoalState> StartDirectAsync(
        string objective,
        List<string>? constraints,
        int? tokenBudget,
        string? systemPrompt,
        CancellationToken cancellationToken) {

        if (_run.State != null && _run.State.Status == GoalStatus.Pursuing) {
            throw new InvalidOperationException(L.T(StringKey.GoalEngineAlreadyRunning));
        }

        var goalId = GenerateGoalId();
        _run.State = new GoalState {
            GoalId = goalId,
            Objective = objective,
            Status = GoalStatus.Pursuing,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget
        };

        _run.ChatHistory.Clear();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            _run.ChatHistory.AddSystemMessage(systemPrompt);
        _run.ChatHistory.AddUserMessage(objective);


        await SwitchToGoalPermissionModeAsync(cancellationToken).ConfigureAwait(false);

        await RegisterMainAgentAsync(_run.State.GoalId, objective, tokenBudget).ConfigureAwait(false);

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineStarting),
            _run.State.GoalId, objective, tokenBudget?.ToString() ?? L.T(StringKey.GoalEngineBudgetUnlimited));

        _run.EngineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));

        await PersistStateAsync(cancellationToken).ConfigureAwait(false);

        return SnapshotOf(_run.State);
    }

    /// <summary>
    /// 异步暂停目标 — 状态转为 Paused 并停止引擎循环
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task PauseAsync(CancellationToken cancellationToken = default) {
        var cmd = new PauseCmd { CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task PauseViaPipelineAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        _run.State.Status = GoalStatus.Paused;
        _run.State.PausedAt = _deps.Clock.GetUtcNow();


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Pause,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Paused },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEnginePaused), _run.State?.GoalId);
    }

    private async Task PauseDirectAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        _run.State.Status = GoalStatus.Paused;
        _run.State.PausedAt = _deps.Clock.GetUtcNow();


        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEnginePaused), _run.State?.GoalId);
    }

    /// <summary>
    /// 异步恢复目标 — 状态转为 Pursuing 并重启引擎循环
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task ResumeAsync(CancellationToken cancellationToken = default) {
        var cmd = new ResumeCmd { CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task ResumeViaPipelineAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Paused) return;

        _run.State.Status = GoalStatus.Pursuing;
        _run.State.PausedAt = null;


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Resume,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Pursuing },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        if (ctx.ShouldStartEngineLoop) {
            var continuationPrompt = ContinuationPromptBuilder.BuildContinuationPrompt(
                _run.State?.Objective ?? throw new InvalidOperationException("GoalState is not initialized."),
                _run.State.Constraints,
                _run.State.TokensUsed,
                _run.State.TokenBudget,
                _run.State.LastEvaluation?.Reason ?? L.T(StringKey.GoalEngineUserResumeReason));

            _run.ChatHistory.AddSystemMessage(continuationPrompt);

            _run.EngineCts?.Cancel();
            _run.EngineCts?.Dispose();
            _run.EngineCts = new CancellationTokenSource();
            _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineResumed), _run.State?.GoalId);
    }

    private async Task ResumeDirectAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Paused) return;

        _run.State.Status = GoalStatus.Pursuing;
        _run.State.PausedAt = null;


        var continuationPrompt = ContinuationPromptBuilder.BuildContinuationPrompt(
            _run.State?.Objective ?? throw new InvalidOperationException("GoalState is not initialized."),
            _run.State.Constraints,
            _run.State.TokensUsed,
            _run.State.TokenBudget,
            _run.State.LastEvaluation?.Reason ?? L.T(StringKey.GoalEngineUserResumeReason));

        _run.ChatHistory.AddSystemMessage(continuationPrompt);

        _run.EngineCts?.Cancel();
        _run.EngineCts?.Dispose();
        _run.EngineCts = new CancellationTokenSource();
        _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineResumed), _run.State?.GoalId);
    }

    /// <summary>
    /// 异步清除目标 — 状态转为 Unmet 并停止引擎循环
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task ClearAsync(CancellationToken cancellationToken = default) {
        var cmd = new ClearCmd { CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task ClearViaPipelineAsync(CancellationToken cancellationToken) {

        if (_run.State == null) return;

        _run.State.Status = GoalStatus.Unmet;
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Clear,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Unmet },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        if (ctx.ShouldCancelEngineLoop) {
            _run.EngineCts?.Cancel();
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCleared), _run.State?.GoalId);
    }

    private async Task ClearDirectAsync(CancellationToken cancellationToken) {

        if (_run.State == null) return;

        _run.State.Status = GoalStatus.Unmet;
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();


        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(cancellationToken).ConfigureAwait(false);
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCleared), _run.State?.GoalId);
    }

    /// <summary>
    /// 持久化当前目标状态到 IGoalStateStore（异常不抛出，仅记录日志）。
    /// </summary>
    private async Task PersistStateAsync(CancellationToken ct) {
        if (_deps.StateStore is null || _run.State is null)
            return;
        try {
            if (_run.SessionId is not null)
                _run.State.SessionId = _run.SessionId;
            _run.State.PersistedHistory = [.. _run.ChatHistory.Select(m => new ApiMessageDocument
            {
                Role = m.Role.ToString().ToLowerInvariant(),
                Content = m.Content ?? string.Empty
            })];
            await _deps.StateStore.SaveAsync(_run.State, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[GoalEngine] 状态持久化失败: {GoalId}", _run.State.GoalId);
        }
    }

    /// <summary>
    /// 从持久化存储恢复活跃目标状态 — 进程重启后调用以恢复未完成的目标。
    /// 指定 goalId 时恢复该特定目标；未指定时恢复第一个活跃目标（单 goal 场景）。
    /// </summary>
    public async Task RehydrateAsync(CancellationToken cancellationToken = default, string? goalId = null) {
        var cmd = new RehydrateCmd { CancellationToken = cancellationToken, GoalId = goalId };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task RehydrateCoreAsync(CancellationToken cancellationToken, string? goalId) {
        if (_deps.StateStore is null || _run.SessionId is null) return;
        try {
            GoalState? target;
            if (goalId is not null) {
                target = await _deps.StateStore.LoadAsync(_run.SessionId, goalId, cancellationToken).ConfigureAwait(false);
            } else {
                var activeGoals = await _deps.StateStore.GetActiveGoalsAsync(_run.SessionId, cancellationToken).ConfigureAwait(false);
                target = activeGoals.Count > 0 ? activeGoals[0] : null;
            }

            if (target is null) return;

            var first = target;

            _run.State = first;
            _run.ChatHistory.Clear();
            if (first.PersistedHistory is not null) {
                foreach (var doc in first.PersistedHistory) {
                    var role = Enum.TryParse<MessageRole>(doc.Role, ignoreCase: true, out var r) ? r : MessageRole.User;
                    _run.ChatHistory.Add(new ApiMessage(role, doc.Content));
                }
            }

            _deps.Logger?.LogInformation("[GoalEngine] 从持久化恢复目标: {GoalId} (状态: {Status})", first.GoalId, first.Status);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[GoalEngine] 恢复目标状态失败");
        }
    }

    /// <summary>
    /// 异步标记目标完成 — 状态转为 Achieved 并设置完成信号
    /// </summary>
    /// <param name="reason">完成原因</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task MarkCompletedAsync(string reason, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var cmd = new MarkCompletedCmd { Reason = reason, CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task MarkCompletedViaPipelineAsync(string reason, CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        _run.State.Status = GoalStatus.Achieved;
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.Completed(reason);


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.MarkCompleted,
            Reason = reason,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Achieved },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        if (ctx.ShouldCancelEngineLoop) {
            _run.EngineCts?.Cancel();
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        if (ctx.ShouldSignalCompletion) {
            _run.CompletionTcs?.TrySetResult();
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCompletedByModel), _run.State?.GoalId, reason);
    }

    private async Task MarkCompletedDirectAsync(string reason, CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        _run.State.Status = GoalStatus.Achieved;
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.Completed(reason);


        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(cancellationToken).ConfigureAwait(false);
        _run.CompletionTcs?.TrySetResult();
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCompletedByModel), _run.State?.GoalId, reason);
    }

    /// <summary>
    /// 异步标记目标未完成 — 状态转为 Unmet 并设置完成信号
    /// </summary>
    /// <param name="reason">未完成原因</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task MarkUnmetAsync(string reason, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var cmd = new MarkUnmetCmd { Reason = reason, CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task MarkUnmetViaPipelineAsync(string reason, CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        _run.State.Status = GoalStatus.Unmet;
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.NotCompleted(reason);


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.MarkUnmet,
            Reason = reason,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Unmet },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        if (ctx.ShouldCancelEngineLoop) {
            _run.EngineCts?.Cancel();
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        if (ctx.ShouldSignalCompletion) {
            _run.CompletionTcs?.TrySetResult();
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineUnmetByModel), _run.State?.GoalId, reason);
    }

    private async Task MarkUnmetDirectAsync(string reason, CancellationToken cancellationToken) {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        _run.State.Status = GoalStatus.Unmet;
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.NotCompleted(reason);


        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(cancellationToken).ConfigureAwait(false);
        _run.CompletionTcs?.TrySetResult();
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineUnmetByModel), _run.State?.GoalId, reason);
    }

    private async Task RunGoalLoopAsync(CancellationToken ct) {
        try {
            if (_run.GoalGraph is null || _run.GraphEngine is null || _run.State is null) {
                throw new InvalidOperationException("GoalGraph 未构建 — BuildDefaultGraphIfAbsent 应确保 Graph 总是可用");
            }

            _deps.Logger?.LogInformation("[GoalEngine] 使用 Graph 引擎执行: {GraphName}", _run.GoalGraph.Name);
            _run.State = await _run.GraphEngine.ExecuteAsync(_run.GoalGraph, _run.State, _run.ChatHistory, ct).ConfigureAwait(false);
        } finally {
            _run.CompletionTcs?.TrySetResult();
        }
    }

    private string GenerateGoalId() {
        var counter = Interlocked.Increment(ref _run.GoalCounter);
        return $"goal_{counter:D4}_{_deps.Clock.GetUtcNow():yyyyMMddHHmmss}";
    }

    private ValueTask OnHeartbeatAsync(CancellationToken cancellationToken) {
        _deps.Logger?.LogDebug(L.T(StringKey.GoalEngineHeartbeatTriggered),
            _run.State?.GoalId, _run.State?.TurnsCompleted);

        CheckStagnationAndAlert();

        return ValueTask.CompletedTask;
    }

    private const int StagnationElapsedThresholdSeconds = 60;
    private const int StagnationMaxTurnsThreshold = 3;
    private const int StagnationCooldownSeconds = 60;

    private void CheckStagnationAndAlert() {
        if (_run.State is null || _run.State.Status != GoalStatus.Pursuing)
            return;

        var elapsedSeconds = (int)_run.State.Elapsed.TotalSeconds;
        if (elapsedSeconds < StagnationElapsedThresholdSeconds)
            return;

        if (_run.State.TurnsCompleted >= StagnationMaxTurnsThreshold)
            return;

        if (_run.State.LastEvaluation is { IsCompleted: true })
            return;

        if (_run.State.StagnationAlertedAt.HasValue) {
            var sinceLastAlert = (_deps.Clock.GetUtcNow() - _run.State.StagnationAlertedAt.Value).TotalSeconds;
            if (sinceLastAlert < StagnationCooldownSeconds)
                return;
        }

        var alertPrompt = ContinuationPromptBuilder.BuildStagnationAlertPrompt(
            _run.State.Objective,
            elapsedSeconds,
            _run.State.TurnsCompleted);

        _run.ChatHistory.AddSystemMessage(alertPrompt);
        _run.State.StagnationAlertedAt = _deps.Clock.GetUtcNow();

        _deps.Logger?.LogWarning(
            "Stagnation alert injected for goal {GoalId}: elapsed={Elapsed}s, turns={Turns}",
            _run.State.GoalId, elapsedSeconds, _run.State.TurnsCompleted);
    }

    /// <summary>
    /// 异步释放 — 取消引擎循环、重置心跳并释放资源
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _run.Disposed, 1) != 0) return;

        _commandChannel.Writer.TryComplete();
        try {
            await (_run.ConsumerTask ?? Task.CompletedTask).ConfigureAwait(false);
        } catch (OperationCanceledException) {
        }

        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);

        if (_run.EngineLoop != null) {
            try {
                await _run.EngineLoop.ConfigureAwait(false);
            } catch (OperationCanceledException) {
            }
        }

        if (_run.SavedPermissionMode.HasValue) {
            await RestorePermissionModeAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await _deps.Heartbeat.DisposeAsync().ConfigureAwait(false);
        _run.EngineCts?.Dispose();
        _run.EngineCts = null;
        var graphEngine = _run.GraphEngine;
        if (graphEngine is not null) await graphEngine.DisposeAsync().ConfigureAwait(false);
        _run.GraphEngine = null;
        _run.CompletionTcs?.TrySetCanceled();
    }

    private async Task SwitchToGoalPermissionModeAsync(CancellationToken cancellationToken) {
        if (_deps.PermissionManager == null) return;

        try {
            var currentMode = await _deps.PermissionManager.GetCurrentModeAsync(cancellationToken).ConfigureAwait(false);
            if (currentMode is PermissionMode.Bypass or PermissionMode.Unattended) {
                _deps.Logger?.LogInformation("[GoalEngine] 当前权限模式为 {Mode}，跳过切换到 Unattended", currentMode);
                return;
            }

            _run.SavedPermissionMode = currentMode;
            await _deps.PermissionManager.SetPermissionModeAsync(PermissionMode.Unattended, cancellationToken).ConfigureAwait(false);
            _deps.Logger?.LogInformation(L.T(StringKey.PermissionModeSwitched), _run.SavedPermissionMode, PermissionMode.Unattended);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, L.T(StringKey.PermissionModeSwitchFailed));
            _run.SavedPermissionMode = null;
        }
    }

    private async Task RestorePermissionModeAsync(CancellationToken cancellationToken) {
        if (_deps.PermissionManager == null || !_run.SavedPermissionMode.HasValue) return;

        try {
            await _deps.PermissionManager.SetPermissionModeAsync(_run.SavedPermissionMode.Value, cancellationToken).ConfigureAwait(false);
            _deps.Logger?.LogInformation(L.T(StringKey.PermissionModeRestored), _run.SavedPermissionMode.Value);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, L.T(StringKey.PermissionModeRestoreFailed));
        } finally {
            _run.SavedPermissionMode = null;
        }
    }

    private async Task RegisterMainAgentAsync(string goalId, string objective, int? tokenBudget) {
        var mainAgents = Core.Agents.Coordinator.AgentBase.GetMainAgents();
        if (mainAgents.Count > 0) {
            _deps.Logger?.LogInformation("[GoalEngine] mainAgent 已存在: {AgentId}, 跳过注册", mainAgents[0].Id);
            return;
        }

        if (_deps.ServiceProvider is null) {
            _deps.Logger?.LogWarning("[GoalEngine] IServiceProvider 未注入，无法创建 mainAgent，Goal={GoalId}", goalId);
            return;
        }

        var queryEngine = _deps.ServiceProvider.GetService<IQueryEngine>();
        if (queryEngine is null) {
            _deps.Logger?.LogWarning("[GoalEngine] IQueryEngine 未注入，无法创建 mainAgent，Goal={GoalId}", goalId);
            return;
        }

        var agentFactory = _deps.ServiceProvider.GetService<IAgentFactory>();
        if (agentFactory is null) {
            _deps.Logger?.LogWarning("[GoalEngine] IAgentFactory 未注入，无法创建 mainAgent，Goal={GoalId}", goalId);
            return;
        }

        var mainAgent = agentFactory.Create(
            task: objective,
            options: new SubAgentOptions { DisplayName = "mainAgent", Role = AgentRole.Coordinator },
            queryEngine: queryEngine,
            logger: _deps.Logger,
            clock: _deps.Clock,
            name: "mainAgent",
            role: AgentRole.Coordinator,
            goalId: goalId);

        // 队长(main agent)侧延迟邮件注入 — 与 ForkSpawnMiddleware 给 fork 注入对齐
        // main agent 不走 ForkSpawnMiddleware, 需在此显式注入; Agent 空闲时立即读取邮件
        var deferredMailService = _deps.ServiceProvider.GetService<JoinCode.Abstractions.Interfaces.IDeferredMailService>();
        if (deferredMailService is not null) {
            mainAgent.Ports.DeferredMailService = deferredMailService;
        }

        var spawnPipeline = _deps.ServiceProvider.GetService<Infrastructure.Pipeline.MiddlewarePipeline<Core.Agents.UnifiedSpawnContext>>();
        if (spawnPipeline is not null) {
            try {
                var context = new Core.Agents.UnifiedSpawnContext {
                    Task = objective,
                    IsMainAgent = true,
                    Agent = mainAgent,
                };
                await spawnPipeline.ExecuteAsync(context, default).ConfigureAwait(false);
            } catch (Exception ex) {
                _deps.Logger?.LogWarning(ex, "[GoalEngine] 主代理走统一管道失败，回退到直接创建");
            }
        }

        _deps.Logger?.LogInformation("[GoalEngine] mainAgent 创建并注册到 SessionScope: {AgentId}, Goal={GoalId}", mainAgent.ObjectId.UniqueId, goalId);
    }

    private async Task ConsumeCommandsAsync() {
        await foreach (var cmd in _commandChannel.Reader.ReadAllAsync()) {
            try {
                await ProcessCommandAsync(cmd).ConfigureAwait(false);
            } catch (Exception ex) {
                cmd.Reply.TrySetException(ex);
            }
        }
    }

    private async Task ProcessCommandAsync(GoalEngineCommand cmd) {
        switch (cmd) {
            case StartCmd c:
                BuildDefaultGraphIfAbsent(c.Objective, c.TokenBudget);
                GoalState startResult;
                if (_deps.LifecyclePipeline is not null) {
                    startResult = await StartViaPipelineAsync(c.Objective, c.Constraints, c.TokenBudget, c.SystemPrompt, c.CancellationToken).ConfigureAwait(false);
                } else {
                    startResult = await StartDirectAsync(c.Objective, c.Constraints, c.TokenBudget, c.SystemPrompt, c.CancellationToken).ConfigureAwait(false);
                }
                c.Reply.SetResult(startResult);
                break;

            case PauseCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await PauseViaPipelineAsync(c.CancellationToken).ConfigureAwait(false);
                } else {
                    await PauseDirectAsync(c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case ResumeCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await ResumeViaPipelineAsync(c.CancellationToken).ConfigureAwait(false);
                } else {
                    await ResumeDirectAsync(c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case ClearCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await ClearViaPipelineAsync(c.CancellationToken).ConfigureAwait(false);
                } else {
                    await ClearDirectAsync(c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case RehydrateCmd c:
                await RehydrateCoreAsync(c.CancellationToken, c.GoalId).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case MarkCompletedCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await MarkCompletedViaPipelineAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                } else {
                    await MarkCompletedDirectAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case MarkUnmetCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await MarkUnmetViaPipelineAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                } else {
                    await MarkUnmetDirectAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;
        }
    }

    private abstract class GoalEngineCommand {
        internal TaskCompletionSource<object?> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class StartCmd : GoalEngineCommand {
        internal required string Objective { get; init; }
        internal List<string> Constraints { get; init; } = [];
        internal int? TokenBudget { get; init; }
        internal string? SystemPrompt { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class PauseCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class ResumeCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class ClearCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class RehydrateCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
        internal string? GoalId { get; init; }
    }

    private sealed class MarkCompletedCmd : GoalEngineCommand {
        internal required string Reason { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class MarkUnmetCmd : GoalEngineCommand {
        internal required string Reason { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }
}