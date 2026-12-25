namespace Core.Agents.Coordinator;

/// <summary>
/// Agent协调器 - 提供高级协调功能，包括重试策略、断路器模式、资源清理等
/// 职责：协调 IAgentLifecycleManager、IAgentWorktreeManager、IMailbox、IAgentExecutionEngine
/// </summary>
public sealed partial class AgentCoordinator : ServiceEntity, ISubAgentCoordinator, ITeammateObserver, ISubAgentConcurrencyUpdater {
    private readonly IAgentLifecycleManager _lifecycleManager;
    private readonly IAgentWorktreeManager _worktreeManager;
    private readonly IMailbox _messageBroker;
    private readonly IAgentExecutionEngine _executionEngine;
    private readonly IClockService _clock;
    private readonly ILogger<AgentCoordinator>? _logger;
    private readonly SubagentStopHookRunner _stopHookRunner;
    private readonly IForkSubAgentManager? _forkManager;
    private readonly ISwarmPermissionBridge? _permissionBridge;
    private readonly TeammateReconnectDispatcher _reconnectDispatcher;
    private readonly AgentStateMachine _stateMachine;

    private volatile ImmutableHamT<AgentId, AgentExecutionContext> _executionContexts = ImmutableHamT<AgentId, AgentExecutionContext>.Empty;
    private readonly Core.Lifecycle.AgentStartTimer _agentStartTimer = new();
    private readonly SecretaryRegistry _secretaryRegistry;
    private readonly MiddlewarePipeline<AgentDisposeContext> _disposePipeline;
    private readonly MiddlewarePipeline<UnifiedSpawnContext> _spawnPipeline;
    private readonly ISubAgentSpawnPermit _spawnPermits;
    private readonly bool _ownsSpawnPermits;

    /// <summary>Agent 任务状态变更事件，参数携带 Agent ID 与新旧状态</summary>
    public event EventHandler<AgentTaskStatusChangedEventArgs>? TaskStatusChanged;
    /// <summary>队友变更事件，参数携带 Agent ID 与新旧状态（按 AgentStatus 映射）</summary>
    public event EventHandler<TeammateChangedEventArgs>? TeammateChanged;

    /// <summary>
    /// 构造 Agent 协调器实例
    /// </summary>
    /// <param name="core">核心依赖包，包含生命周期、Worktree、消息邮箱、执行引擎与状态机</param>
    /// <param name="clock">时钟服务，用于记录执行时间</param>
    /// <param name="disposePipeline">Agent 释放管道</param>
    /// <param name="spawnPipeline">Agent 生成管道</param>
    /// <param name="permission">可选权限依赖包，包含 Swarm 权限桥接</param>
    /// <param name="team">可选团队依赖包，包含队友重连服务</param>
    /// <param name="forkManager">可选 Fork 子代理管理器</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="subAgentContextAccessor">可选子代理上下文访问器，缺省时使用默认实现</param>
    /// <param name="subagentStopHookManager">可选子代理停止 Hook 管理器</param>
    /// <param name="concurrencyOptions">可选并发选项，控制 spawn 并发上限</param>
    /// <param name="autoRebaseService">可选自动 rebase 服务，用于 SubagentStop 时同步主干</param>
    /// <param name="spawnPermit">可选共享执行许可池；缺省时自建并持有</param>
    public AgentCoordinator(
        AgentCoreDependencies core,
        IClockService clock,
        MiddlewarePipeline<AgentDisposeContext> disposePipeline,
        MiddlewarePipeline<UnifiedSpawnContext> spawnPipeline,
        AgentPermissionDependencies? permission = null,
        AgentTeamDependencies? team = null,
        IForkSubAgentManager? forkManager = null,
        ILogger<AgentCoordinator>? logger = null,
        ISubAgentContextAccessor? subAgentContextAccessor = null,
        ISubagentStopHookManager? subagentStopHookManager = null,
        SubAgentConcurrencyOptions? concurrencyOptions = null,
        IAutoRebaseService? autoRebaseService = null,
        ISubAgentSpawnPermit? spawnPermit = null) {
        _lifecycleManager = core.LifecycleManager ?? throw new ArgumentNullException(nameof(core.LifecycleManager));
        _worktreeManager = core.WorktreeManager ?? throw new ArgumentNullException(nameof(core.WorktreeManager));
        _messageBroker = core.MessageBroker ?? throw new ArgumentNullException(nameof(core.MessageBroker));
        _executionEngine = core.ExecutionEngine ?? throw new ArgumentNullException(nameof(core.ExecutionEngine));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _disposePipeline = disposePipeline ?? throw new ArgumentNullException(nameof(disposePipeline));
        _spawnPipeline = spawnPipeline ?? throw new ArgumentNullException(nameof(spawnPipeline));
        _logger = logger;
        _stopHookRunner = new SubagentStopHookRunner(subAgentContextAccessor, subagentStopHookManager, autoRebaseService, _logger);
        _forkManager = forkManager;
        _permissionBridge = permission?.PermissionBridge;
        _reconnectDispatcher = new TeammateReconnectDispatcher(team?.ReconnectService, _logger);
        _secretaryRegistry = new SecretaryRegistry((task, opts, ct) => SpawnSubAgentAsync(task, opts, ct), _logger);

        var options = concurrencyOptions ?? new SubAgentConcurrencyOptions();
        _ownsSpawnPermits = spawnPermit is null;
        _spawnPermits = spawnPermit ?? new SubAgentSpawnPermitPool(options);

        _stateMachine = core.StateMachine;
        _stateMachine.SetStateChangedHandler(OnStateChanged);
    }

    private void OnStateChanged(object? sender, AgentStateChangedEventArgs e) {
        TaskStatusChanged?.Invoke(this, new AgentTaskStatusChangedEventArgs(TaskId.From(e.AgentId.Value), e.OldState, e.NewState));
        TeammateChanged?.Invoke(this, new TeammateChangedEventArgs {
            AgentId = e.AgentId,
            OldState = e.OldState.ToAgentStatus(),
            NewState = e.NewState.ToAgentStatus(),
        });
    }

    /// <summary>
    /// 释放 spawn 许可池资源
    /// </summary>
    public override void Dispose() {
        _stateMachine.SetStateChangedHandler(null);
        if (_ownsSpawnPermits && _spawnPermits is IDisposable disposable) disposable.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// 热重载 spawn 并发上限 — 许可池整体换新容量（ADR 0048）
    /// </summary>
    public void UpdateConcurrencyOptions(SubAgentConcurrencyOptions options) {
        var newLimit = Math.Max(1, options.MaxConcurrentSpawns);
        _spawnPermits.UpdateConcurrencyOptions(options);
        _logger?.LogInformation("spawn 并发上限已热重载为 {Limit}", newLimit);
    }


    /// <summary>
    /// 生成单个子 Agent — 通过 spawn 信号量限流后委托 spawn 管道执行
    /// </summary>
    /// <param name="task">子 Agent 任务描述</param>
    /// <param name="options">子 Agent 选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="parentSessionId">可选父会话 ID，用于生成自定义唯一标识</param>
    /// <returns>已生成的子 Agent 实例</returns>
    public async Task<IAgent> SpawnSubAgentAsync(string task, SubAgentOptions? options = null, CancellationToken cancellationToken = default, SessionId? parentSessionId = null) {
        using var spawnPermit = await _spawnPermits.AcquireAsync(cancellationToken).ConfigureAwait(false);
        var ctx = new UnifiedSpawnContext {
            Task = task,
            SubOptions = options,
            CancellationToken = cancellationToken,
            ParentSessionId = parentSessionId,
        };
        await _spawnPipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);

        if (ctx.Agent is not null) {
            if (ctx.SpawnedAt != default) {
                _agentStartTimer.Record(ctx.AgentId, ctx.SpawnedAt);
            }
            if (ctx.ExecutionContext is not null) {
                SetExecutionContext(ctx.AgentId, ctx.ExecutionContext);
            }
        }

        return ctx.Agent ?? throw new InvalidOperationException("Spawn pipeline completed without agent");
    }

    /// <summary>
    /// 批量生成子 Agent — 并行调用 SpawnSubAgentAsync
    /// </summary>
    /// <param name="tasks">子 Agent 任务描述集合</param>
    /// <param name="options">共享的子 Agent 选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已生成的子 Agent 列表</returns>
    public async Task<IReadOnlyList<IAgent>> SpawnSubAgentsAsync(IEnumerable<string> tasks, SubAgentOptions? options = null, CancellationToken cancellationToken = default) {
        var taskList = tasks.ToList();
        var spawnTasks = taskList
            .Select(task => SpawnSubAgentAsync(task, options, cancellationToken))
            .ToList();

        var agents = await Task.WhenAll(spawnTasks).ConfigureAwait(false);
        return agents.ToList();
    }

    /// <summary>
    /// T2.4: 确保队长秘书已 spawn 常驻 — 委托给 SecretaryRegistry
    /// 秘书职责：队长改热文件时找调用点+批量改+编译自检；整理任务表(DAG)；发广播邮件；记录任务状态
    /// 通信：队长通过 IMailbox 给秘书派活，秘书做完回结果
    /// </summary>
    /// <param name="ownerId">队长标识（goalId 或 agentId）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>秘书的 agentId</returns>
    public Task<string> EnsureSecretaryAsync(string ownerId, CancellationToken cancellationToken = default) {
        return _secretaryRegistry.EnsureSecretaryAsync(ownerId, cancellationToken);
    }

    /// <summary>
    /// T2.4: 获取队长的秘书 agentId（已 spawn 则返回，未 spawn 则 null）— 委托给 SecretaryRegistry
    /// </summary>
    public string? GetSecretaryId(string ownerId) => _secretaryRegistry.GetSecretaryId(ownerId);

    /// <summary>
    /// 获取指定 Agent 的执行结果
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>执行结果；不存在时返回 null</returns>
    public async Task<SubAgentResult?> GetResultAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        return await _lifecycleManager.GetResultAsync(agentId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取所有 Agent 的执行结果字典
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>Agent ID 到执行结果的映射</returns>
    public async Task<IReadOnlyDictionary<string, SubAgentResult>> GetAllResultsAsync(CancellationToken cancellationToken = default) {
        return await _lifecycleManager.GetAllResultsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 等待所有 Agent 进入终态
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public Task WaitAllAsync(CancellationToken cancellationToken = default) => _lifecycleManager.WaitAllAsync(cancellationToken);

    /// <summary>
    /// 获取 Agent 状态报告
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>状态报告</returns>
    public async Task<AgentStateReport> GetStateReportAsync(CancellationToken cancellationToken = default) {
        return await _lifecycleManager.GetStateReportAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取协调器综合报告 — 包含状态统计、平均执行时间与重试统计
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>协调器报告</returns>
    public async Task<CoordinatorReport> GetCoordinatorReportAsync(CancellationToken cancellationToken = default) {
        var stateReport = await _lifecycleManager.GetStateReportAsync(cancellationToken).ConfigureAwait(false);
        var contexts = _executionContexts.Values;

        return new CoordinatorReport {
            TotalAgents = stateReport.TotalAgents,
            PendingCount = stateReport.PendingCount,
            RunningCount = stateReport.RunningCount,
            PausedCount = stateReport.PausedCount,
            CompletedCount = stateReport.CompletedCount,
            FailedCount = stateReport.FailedCount,
            CancelledCount = stateReport.CancelledCount,
            Agents = stateReport.Agents.Select(a => new AgentInfo {
                Id = a.AgentId.Value,
                Task = a.Task,
                State = a.CurrentState,
                ExecutionTimeMs = a.ExecutionTimeMs
            }).ToList(),
            AverageExecutionTimeMs = ExecutionStatisticsCalculator.CalculateAverageExecutionTime(contexts),
            TotalRetries = contexts.Sum(c => c.RetryCount),
            AgentsWithRetries = contexts.Count(c => c.RetryCount > 0)
        };
    }

    /// <summary>
    /// 获取指定 Agent 的 Worktree 会话
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>Worktree 会话；不存在时返回 null</returns>
    public Task<AgentWorktreeSession?> GetWorktreeSessionAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        return _worktreeManager.GetWorktreeSessionAsync(agentId, cancellationToken);
    }

    /// <summary>
    /// 获取所有 Worktree 会话
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>Agent ID 到 Worktree 会话的映射</returns>
    public Task<IReadOnlyDictionary<string, AgentWorktreeSession>> GetAllWorktreeSessionsAsync(CancellationToken cancellationToken = default) {
        return _worktreeManager.GetAllWorktreeSessionsAsync(cancellationToken);
    }

    /// <summary>
    /// 获取Agent的执行上下文
    /// </summary>
    public AgentExecutionContext? GetExecutionContext(AgentId agentId) {
        _executionContexts.TryGetValue(agentId, out var context);
        return context;
    }

    /// <summary>
    /// 获取Agent的执行持续时间
    /// </summary>
    public TimeSpan? GetAgentExecutionDuration(AgentId agentId) {
        if (_agentStartTimer.TryGet(agentId) is not { } startTime) {
            return null;
        }

        if (_executionContexts.TryGetValue(agentId, out var context) && context.LastExecutionEnd.HasValue) {
            return context.LastExecutionEnd.Value - startTime;
        }

        return _clock.GetUtcNow() - startTime;
    }



    /// <summary>
    /// 停止指定 Agent — 取消其令牌并标记为已取消状态
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否成功停止</returns>
    public async Task<bool> StopAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        var agent = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
        if (agent == null) {
            _logger?.LogWarning("[AgentCoordinator] 无法停止不存在的Agent {AgentId}", agentId);
            return false;
        }

        if (agent.Status != TaskExecutionStatus.Running && agent.Status != TaskExecutionStatus.Pending) {
            _logger?.LogWarning("[AgentCoordinator] Agent {AgentId} 状态为 {State}，无法停止", agentId, agent.Status);
            return false;
        }

        _logger?.LogInformation("[AgentCoordinator] 停止Agent {AgentId}", agentId);

        agent.Cancel();
        agent.Status = TaskExecutionStatus.Cancelled;

        UpdateExecutionContext(agentId, ctx => ctx with { Outcome = AgentOutcome.Cancelled });

        return await _lifecycleManager.CancelAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取正在运行的 Agent 列表
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>运行中 Agent 信息集合</returns>
    public Task<IEnumerable<RunningAgentInfo>> GetRunningAgentsAsync(CancellationToken cancellationToken = default) {
        return _lifecycleManager.GetRunningAgentsAsync(cancellationToken);
    }

    /// <summary>
    /// 按 ID 获取运行中的 Agent — 委托到 IAgentLifecycleManager，O(1) 字典查找
    /// </summary>
    /// <param name="agentId">Agent ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>运行中的 Agent 信息；不存在或非运行状态返回 null</returns>
    public Task<RunningAgentInfo?> GetRunningAgentByIdAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        return _lifecycleManager.GetRunningAgentByIdAsync(agentId, cancellationToken);
    }

    /// <summary>
    /// 获取正在运行或暂停的队友列表
    /// </summary>
    /// <returns>队友信息列表</returns>
    public async Task<IReadOnlyList<TeammateInfo>> GetRunningTeammatesAsync() {
        var report = await _lifecycleManager.GetStateReportAsync(CancellationToken.None).ConfigureAwait(false);
        return report.Agents
            .Where(a => a.CurrentState == TaskExecutionStatus.Running || a.CurrentState == TaskExecutionStatus.Paused)
            .Select(MapToTeammateInfo)
            .ToList();
    }

    private static TeammateInfo MapToTeammateInfo(AgentStateInfo info) {
        var options = info.Options;
        var progress = info.Progress;
        return new TeammateInfo {
            Id = info.AgentId.Value,
            DisplayName = options?.DisplayName ?? info.AgentId.Value,
            SpinnerVerb = options?.SpinnerVerb ?? "Working",
            ColorHex = options?.ColorHex ?? "#2587EB",
            State = info.CurrentState.ToAgentStatus(),
            StartedAt = info.StartedAt,
            TokenCount = progress?.TokenCount ?? 0,
            ToolUseCount = progress?.ToolUseCount ?? 0,
            LastActivity = progress?.LastActivity?.ActivityDescription ?? info.Task,
            RecentActivities = progress?.RecentActivities?.ToList(),
        };
    }



    /// <summary>
    /// 批量释放所有Agent资源（并行执行）
    /// </summary>
    public async Task DisposeAllAgentsAsync(CancellationToken cancellationToken = default) {
        var agentIds = _executionContexts.Keys.ToList();

        _logger?.LogInformation("[AgentCoordinator] 批量释放 {Count} 个Agent资源", agentIds.Count);

        var disposeTasks = agentIds.Select(agentId => DisposeAgentAsync(agentId, cancellationToken));
        await Task.WhenAll(disposeTasks).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取执行统计信息 — 委托给 ExecutionStatisticsCalculator
    /// </summary>
    public ExecutionStatistics GetExecutionStatistics() {
        return ExecutionStatisticsCalculator.BuildStatistics(_executionContexts);
    }



    /// <summary>
    /// Fork 子代理 — 委托给 Fork 子代理管理器
    /// </summary>
    /// <param name="options">Fork 选项</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>Fork 结果</returns>
    public Task<ForkResult> ForkSubAgentAsync(ForkOptions options, CancellationToken ct = default) {
        if (_forkManager == null)
            throw new InvalidOperationException("[AGT006] ForkSubAgentManager 未注册");
        return _forkManager.ForkAsync(options, ct);
    }

    /// <summary>
    /// 同步 Agent 权限 — 委托给 Swarm 权限桥接
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="request">权限同步请求</param>
    /// <param name="ct">取消令牌</param>
    public Task SyncAgentPermissionsAsync(AgentId agentId, PermissionSyncRequest request, CancellationToken ct = default) {
        if (_permissionBridge == null)
            throw new InvalidOperationException("[AGT007] SwarmPermissionBridge 未注册");
        return _permissionBridge.SyncPermissionsAsync(agentId, request, ct);
    }



    private void SetExecutionContext(AgentId key, AgentExecutionContext value) {
        var current = _executionContexts;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _executionContexts, updated, current) == current) return;
            current = _executionContexts;
        }
    }

    /// <summary>
    /// 原子 Read-Modify-Write：CAS 循环内读取最新值 → updater 计算新值 → CAS 替换。
    /// <para>消除 Lost Update：updater 基于最新 existing 计算，而非调用方的旧快照。</para>
    /// </summary>
    /// <returns>更新后的值；key 不存在则 null</returns>
    internal AgentExecutionContext? UpdateExecutionContext(AgentId key, Func<AgentExecutionContext, AgentExecutionContext> updater) {
        while (true) {
            var current = _executionContexts;
            if (!current.TryGetValue(key, out var existing)) return null;
            var newValue = updater(existing);
            var updated = current.SetItem(key, newValue);
            if (Interlocked.CompareExchange(ref _executionContexts, updated, current) == current) return newValue;
        }
    }

    private bool TryRemoveExecutionContext(AgentId key, [NotNullWhen(true)] out AgentExecutionContext? value) {
        value = null;
        var current = _executionContexts;
        while (current.TryGetValue(key, out var existing)) {
            value = existing;
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _executionContexts, updated, current) == current) return true;
            current = _executionContexts;
        }
        return false;
    }

    /// <summary>
    /// 重连已断开的队友 — 委托给 TeammateReconnectDispatcher
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="agentId">目标队友标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>重连结果；服务未注册或重连失败时返回 null</returns>
    public Task<JoinCode.Abstractions.Interfaces.ReconnectResult?> ReconnectDisconnectedTeammateAsync(TeamId teamId, AgentId agentId, CancellationToken cancellationToken = default) {
        return _reconnectDispatcher.ReconnectDisconnectedTeammateAsync(teamId, agentId, cancellationToken);
    }

    /// <summary>
    /// 批量重连团队中所有已断开的队友 — 委托给 TeammateReconnectDispatcher
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>重连结果列表；服务未注册时返回空列表</returns>
    public Task<IReadOnlyList<JoinCode.Abstractions.Interfaces.ReconnectResult>> ReconnectAllDisconnectedAsync(TeamId teamId, CancellationToken cancellationToken = default) {
        return _reconnectDispatcher.ReconnectAllDisconnectedAsync(teamId, cancellationToken);
    }

}