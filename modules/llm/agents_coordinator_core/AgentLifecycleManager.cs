
namespace Core.Agents.Coordinator;

/// <summary>
/// Agent 生命周期管理器 - 负责 Agent 的生成、状态管理和资源释放
/// </summary>
public sealed partial class AgentLifecycleManager : ServiceEntity, IAgentLifecycleManager {
    private readonly IQueryEngine _queryEngine;
    private readonly ILogger? _logger;
    private readonly AgentStateMachine _stateMachine;
    private readonly IToolLifecycleKiller? _toolLifecycleKiller;
    private readonly IAgentFactory _agentFactory;
    private ImmutableHamT<AgentId, AgentEntry> _entries = ImmutableHamT<AgentId, AgentEntry>.Empty;
    private readonly SubAgentLivenessOptions? _livenessOptions;
    private int _agentCounter;

    private sealed record AgentEntry(IAgent Agent, SubAgentResult? Result = null);

    /// <summary>暴露给同程序集内部使用的状态机引用，用于直接查询或驱动状态转换</summary>
    internal AgentStateMachine StateMachine => _stateMachine;

    /// <summary>暴露给同程序集内部使用的卡死防护配置，供 Scanner/Activator 等同程序集组件读取</summary>
    internal SubAgentLivenessOptions? LivenessOptions => _livenessOptions;

    /// <summary>
    /// 构造 Agent 生命周期管理器实例
    /// </summary>
    /// <param name="queryEngine">查询引擎，用于创建子代理</param>
    /// <param name="stateMachine">Agent 状态机，负责跟踪各 Agent 的执行状态</param>
    /// <param name="agentFactory">Agent 工厂，用于创建 Agent 实例</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="livenessOptions">卡死防护配置（L1 超时 + L2 检测参数），null=使用默认值</param>
    /// <param name="toolLifecycleKiller">工具生命周期杀手（ADR 0152，取消/销毁 agent 时杀死其 bash 子进程防孤儿，可选）</param>
    public AgentLifecycleManager(
        IQueryEngine queryEngine,
        AgentStateMachine stateMachine,
        IAgentFactory agentFactory,
        ILogger? logger = null,
        SubAgentLivenessOptions? livenessOptions = null,
        IToolLifecycleKiller? toolLifecycleKiller = null) {
        _queryEngine = queryEngine ?? throw new ArgumentNullException(nameof(queryEngine));
        _logger = logger;
        _stateMachine = stateMachine;
        _agentFactory = agentFactory ?? throw new ArgumentNullException(nameof(agentFactory));
        _livenessOptions = livenessOptions;
        _toolLifecycleKiller = toolLifecycleKiller;
    }

    /// <summary>
    /// 原子添加新 agent 条目 — 无锁 CAS 循环
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AddEntry(AgentId agentId, IAgent agent) {
        while (true) {
            var current = _entries;
            var updated = current.Add(agentId, new AgentEntry(agent));
            if (Interlocked.CompareExchange(ref _entries, updated, current) == current) return;
        }
    }

    /// <summary>
    /// 原子更新 agent 条目 — 无锁 CAS 循环，updater 接收当前条目返回新条目
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void UpdateEntry(AgentId agentId, Func<AgentEntry, AgentEntry> updater) {
        while (true) {
            var current = _entries;
            if (!current.TryGetValue(agentId, out var existing)) return;
            var updated = current.SetItem(agentId, updater(existing));
            if (Interlocked.CompareExchange(ref _entries, updated, current) == current) return;
        }
    }

    /// <summary>
    /// 生成子Agent
    /// </summary>
    public Task<IAgent> SpawnSubAgentAsync(string task, SubAgentOptions? options = null, CancellationToken cancellationToken = default, SessionId? parentSessionId = default) {
        string? customUniqueId = null;
        if (parentSessionId is not null && !parentSessionId.Value.IsEmpty) {
            var counter = Interlocked.Increment(ref _agentCounter);
            customUniqueId = $"{parentSessionId.Value}-sub-{counter:D2}";
        }
        var agent = _agentFactory.Create(
            task,
            options,
            _queryEngine,
            _logger,
            name: options?.DisplayName,
            role: options?.Role ?? AgentRole.Executor,
            variant: options?.Variant,
            systemPrompt: options?.SystemPrompt,

            goalId: options?.GoalId,
            graphNodeId: options?.GraphNodeId,
            customUniqueId: customUniqueId);
        var agentId = AgentId.From(agent.ObjectId.UniqueId);

        AddEntry(agentId, agent);
        _stateMachine.RegisterAgent(agentId, task, options);

        _logger?.LogInformation("[AgentLifecycleManager] 生成子Agent {AgentId}: {Task}", agentId, task);

        return Task.FromResult<IAgent>(agent);
    }

    /// <summary>
    /// 批量生成子Agent
    /// </summary>
    public async Task<IReadOnlyList<IAgent>> SpawnSubAgentsAsync(IEnumerable<string> tasks, SubAgentOptions? options = null, CancellationToken cancellationToken = default) {
        var taskList = tasks.ToList();
        var spawnTasks = taskList
            .Select(task => SpawnSubAgentAsync(task, options, cancellationToken))
            .ToList();

        var agents = await Task.WhenAll(spawnTasks).ConfigureAwait(false);
        return agents.ToList();
    }

    /// <summary>
    /// 执行单个Agent
    /// </summary>
    public async Task<SubAgentResult> ExecuteAsync(IAgent agent, CancellationToken cancellationToken = default) {
        if (!await _stateMachine.TryTransitionAsync(AgentId.From(agent.ObjectId.UniqueId), TaskExecutionStatus.Running, "开始执行", cancellationToken).ConfigureAwait(false)) {
            return CreateErrorResult(AgentId.From(agent.ObjectId.UniqueId), "Agent状态不允许执行");
        }

        try {
            _logger?.LogInformation("[AgentLifecycleManager] 开始执行Agent {AgentId}", AgentId.From(agent.ObjectId.UniqueId));

            var timeoutSeconds = _livenessOptions?.AgentTimeoutSeconds ?? 0;
            if (timeoutSeconds > 0)
                _logger?.LogDebug("[AgentLifecycleManager] Agent {AgentId} 启用 L1 超时保护: {Timeout}s",
                    AgentId.From(agent.ObjectId.UniqueId), timeoutSeconds);
            var result = timeoutSeconds > 0
                ? await ExecuteWithTimeoutAsync(agent, timeoutSeconds, cancellationToken).ConfigureAwait(false)
                : await agent.ExecuteAsync(cancellationToken).ConfigureAwait(false);

            UpdateEntry(AgentId.From(agent.ObjectId.UniqueId), e => e with { Result = result });

            var finalState = result.IsSuccess ? TaskExecutionStatus.Completed : TaskExecutionStatus.Failed;
            await _stateMachine.TryTransitionAsync(AgentId.From(agent.ObjectId.UniqueId), finalState, result.Error, cancellationToken).ConfigureAwait(false);

            _logger?.LogInformation("[AgentLifecycleManager] Agent {AgentId} 执行完成，状态: {State}",
                AgentId.From(agent.ObjectId.UniqueId), finalState);

            return result;
        } catch (TimeoutException ex) {
            _logger?.LogWarning("[AgentLifecycleManager] Agent {AgentId} 执行超时: {Message}", AgentId.From(agent.ObjectId.UniqueId), ex.Message);
            await _stateMachine.TryTransitionAsync(AgentId.From(agent.ObjectId.UniqueId), TaskExecutionStatus.Cancelled, ex.Message, cancellationToken).ConfigureAwait(false);
            return CreateErrorResult(AgentId.From(agent.ObjectId.UniqueId), ex.Message);
        } catch (OperationCanceledException) {
            await _stateMachine.TryTransitionAsync(AgentId.From(agent.ObjectId.UniqueId), TaskExecutionStatus.Cancelled, "任务被取消", cancellationToken).ConfigureAwait(false);
            return CreateErrorResult(AgentId.From(agent.ObjectId.UniqueId), "任务被取消");
        } catch (Exception ex) {
            _logger?.LogError(ex, "[AgentLifecycleManager] Agent {AgentId} 执行失败", AgentId.From(agent.ObjectId.UniqueId));
            await _stateMachine.TryTransitionAsync(AgentId.From(agent.ObjectId.UniqueId), TaskExecutionStatus.Failed, ex.Message, cancellationToken).ConfigureAwait(false);
            return CreateErrorResult(AgentId.From(agent.ObjectId.UniqueId), ex.Message);
        }
    }

    /// <summary>
    /// 带超时的子代理执行 — L1 预防层（ADR 0106）
    /// </summary>
    private async Task<SubAgentResult> ExecuteWithTimeoutAsync(IAgent agent, int timeoutSeconds, CancellationToken ct) {
        return await TimeoutHelper.WithTimeoutAsync(
            token => agent.ExecuteAsync(token),
            TimeSpan.FromSeconds(timeoutSeconds),
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 暂停Agent
    /// </summary>
    public async Task<bool> PauseAgentAsync(AgentId agentId, CancellationToken ct = default) {
        var entry = _entries.GetValueOrDefault(agentId);
        if (entry is not null) {
            entry.Agent.Pause();
            return await _stateMachine.TryTransitionAsync(agentId, TaskExecutionStatus.Paused, "用户暂停", ct).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>
    /// 恢复Agent
    /// </summary>
    public async Task<bool> ResumeAgentAsync(AgentId agentId, CancellationToken ct = default) {
        var entry = _entries.GetValueOrDefault(agentId);
        if (entry is not null) {
            entry.Agent.Resume();
            return await _stateMachine.TryTransitionAsync(agentId, TaskExecutionStatus.Running, "用户恢复", ct).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>
    /// 取消Agent
    /// </summary>
    public async Task<bool> CancelAgentAsync(AgentId agentId, CancellationToken ct = default) {
        var entry = _entries.GetValueOrDefault(agentId);
        if (entry is not null) {
            entry.Agent.Cancel();
            // 取消时杀死其所有工具子进程（ADR 0152 防孤儿进程）
            var killed = _toolLifecycleKiller?.KillByAgent(agentId) ?? 0;
            if (killed > 0)
                _logger?.LogWarning("[AgentLifecycleManager] Agent {AgentId} 取消，杀死 {Count} 个工具子进程", agentId, killed);
            return await _stateMachine.TryTransitionAsync(agentId, TaskExecutionStatus.Cancelled, "用户取消", ct).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>
    /// 取消所有Agent
    /// </summary>
    public async Task CancelAllAsync(CancellationToken ct = default) {
        var snapshot = _entries;
        foreach (var entry in snapshot.Values) {
            entry.Agent.Cancel();
            // 批量取消时杀死其所有工具子进程（ADR 0152 防孤儿进程）
            var killed = _toolLifecycleKiller?.KillByAgent(AgentId.From(entry.Agent.ObjectId.UniqueId)) ?? 0;
            if (killed > 0)
                _logger?.LogWarning("[AgentLifecycleManager] 批量取消 Agent {AgentId}，杀死 {Count} 个工具子进程", AgentId.From(entry.Agent.ObjectId.UniqueId), killed);
        }

        await Task.WhenAll(snapshot.Values.Select(entry =>
            _stateMachine.TryTransitionAsync(AgentId.From(entry.Agent.ObjectId.UniqueId), TaskExecutionStatus.Cancelled, "批量取消", ct).AsTask())).ConfigureAwait(false);

        _logger?.LogInformation("[AgentLifecycleManager] 已取消所有Agent");
    }

    /// <summary>
    /// 重试失败的Agent
    /// </summary>
    public async Task<SubAgentResult?> RetryAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        var entry = _entries.GetValueOrDefault(agentId);
        if (entry is null) {
            return null;
        }

        var agent = entry.Agent;
        var state = _stateMachine.GetState(agentId);
        if (state != TaskExecutionStatus.Failed && state != TaskExecutionStatus.Completed) {
            _logger?.LogWarning("[AgentLifecycleManager] Agent {AgentId} 状态 {State} 不允许重试", agentId, state);
            return null;
        }

        agent.Reset();
        await _stateMachine.TryTransitionAsync(agentId, TaskExecutionStatus.Pending, "准备重试", cancellationToken).ConfigureAwait(false);

        return await ExecuteAsync(agent, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 释放Agent资源 — 直接 Dispose + 杀死工具子进程（对齐 ClaudeCode，无回池复用）
    /// </summary>
    public async Task DisposeAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        IAgent? agent = null;
        while (true) {
            var current = _entries;
            if (!current.TryGetValue(agentId, out var entry)) break;
            var updated = current.Remove(agentId);
            if (Interlocked.CompareExchange(ref _entries, updated, current) == current) {
                agent = entry.Agent;
                break;
            }
        }

        if (agent is not null) {
            _logger?.LogDebug("[AgentLifecycleManager] Agent {AgentId} 状态 {State}，直接 Dispose", agentId, agent.Status);
            KillToolsForAgent(agentId, "Dispose");
            await agent.DisposeAsync().ConfigureAwait(false);
        }
        _stateMachine.RemoveAgent(agentId);
    }

    /// <summary>杀死指定 agent 的所有工具子进程（ADR 0152 防孤儿进程）</summary>
    /// <param name="agentId">agent ID</param>
    /// <param name="reason">杀死原因（日志用）</param>
    private void KillToolsForAgent(AgentId agentId, string reason) {
        var killed = _toolLifecycleKiller?.KillByAgent(agentId) ?? 0;
        if (killed > 0)
            _logger?.LogWarning("[AgentLifecycleManager] Agent {AgentId} {Reason}，杀死 {Count} 个工具子进程", agentId, reason, killed);
    }

    /// <summary>
    /// 获取Agent
    /// </summary>
    public Task<IAgent?> GetAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        return Task.FromResult<IAgent?>(_entries.GetValueOrDefault(agentId)?.Agent);
    }

    /// <summary>
    /// 获取所有Agent
    /// </summary>
    public Task<IReadOnlyCollection<IAgent>> GetAllAgentsAsync(CancellationToken cancellationToken = default) {
        return Task.FromResult<IReadOnlyCollection<IAgent>>(_entries.Values.Select(e => (IAgent)e.Agent).ToList());
    }

    /// <summary>
    /// 获取Agent结果
    /// </summary>
    public Task<SubAgentResult?> GetResultAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        return Task.FromResult(_entries.GetValueOrDefault(agentId)?.Result);
    }

    /// <summary>
    /// 获取所有结果
    /// </summary>

    public Task<IReadOnlyDictionary<string, SubAgentResult>> GetAllResultsAsync(CancellationToken cancellationToken = default) {
        return Task.FromResult<IReadOnlyDictionary<string, SubAgentResult>>(
            _entries
                .Where(kvp => kvp.Value.Result is not null)
                .ToFrozenDictionary(
                    kvp => kvp.Key.Value,
                    kvp => kvp.Value.Result ?? throw new InvalidOperationException($"Agent {kvp.Key} 结果在过滤后为空")));
    }

    /// <summary>
    /// 等待所有Agent完成
    /// </summary>
    public async Task WaitAllAsync(CancellationToken cancellationToken = default) {
        await _stateMachine.WaitAllFinalAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取Agent状态报告
    /// </summary>
    public Task<AgentStateReport> GetStateReportAsync(CancellationToken cancellationToken = default) {
        return Task.FromResult(_stateMachine.GetReport());
    }

    /// <summary>
    /// 获取正在运行的Agent列表
    /// </summary>
    public Task<IEnumerable<RunningAgentInfo>> GetRunningAgentsAsync(CancellationToken cancellationToken = default) {
        var result = _entries.Values
            .Where(e => e.Agent.Status == TaskExecutionStatus.Running)
            .Select(e => new RunningAgentInfo {
                Id = e.Agent.ObjectId.UniqueId,
                Description = e.Agent.Descriptor.Task,
                Role = e.Agent.Options.Role,
                Variant = e.Agent.Options.Variant,
                StartedAt = e.Agent.StartedAt
            })
            .ToList();

        return Task.FromResult<IEnumerable<RunningAgentInfo>>(result);
    }

    /// <summary>
    /// 按 ID 获取运行中的 Agent — O(1) 字典查找
    /// </summary>
    public Task<RunningAgentInfo?> GetRunningAgentByIdAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        if (_entries.TryGetValue(agentId, out var entry) && entry.Agent.Status == TaskExecutionStatus.Running) {
            return Task.FromResult<RunningAgentInfo?>(new RunningAgentInfo {
                Id = entry.Agent.ObjectId.UniqueId,
                Description = entry.Agent.Descriptor.Task,
                Role = entry.Agent.Options.Role,
                Variant = entry.Agent.Options.Variant,
                StartedAt = entry.Agent.StartedAt
            });
        }
        return Task.FromResult<RunningAgentInfo?>(null);
    }

    private string GenerateAgentId() {
        var counter = Interlocked.Increment(ref _agentCounter);
        return $"agent-{counter:D4}-{Guid.NewGuid().ToString("N")[..8]}";
    }

    private static SubAgentResult CreateErrorResult(AgentId agentId, string error) {
        return new SubAgentResult {
            AgentId = agentId,
            IsSuccess = false,
            Output = string.Empty,
            Error = error
        };
    }
}