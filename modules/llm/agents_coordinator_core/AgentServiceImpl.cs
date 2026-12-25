namespace Core.Agents;

/// <summary>
/// AgentServiceImpl 可选依赖聚合 — 4 个可选服务封装为单个参数
/// </summary>
public sealed record AgentServiceDependencies(
    JoinCode.Abstractions.Interfaces.IAgentTranscriptService? TranscriptService = null,
    IMailbox? MessageBroker = null,
    ISwarmPermissionCallbackHandler? PermissionCallbackService = null,
    JoinCode.Abstractions.Interfaces.IAgentMcpServerManager? McpServerManager = null,
    JoinCode.Abstractions.Interfaces.IAgentInputForwardQueue? InputForwardQueue = null,
    JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? OutputChannelManager = null,
    JoinCode.Abstractions.Interfaces.IAgentWorktreeManager? WorktreeManager = null,
    IAgentNameIndex? AgentNameIndex = null,
    JoinCode.Abstractions.Interfaces.IAgentWaker? AgentWaker = null);

/// <summary>
/// Agent 服务实现 — 负责子代理的生成、执行、消息路由、进度跟踪与生命周期管理
/// </summary>
public sealed partial class AgentServiceImpl : ServiceEntity, JoinCode.Abstractions.Interfaces.IAgentService, IDisposable {

    /// <summary>
    /// 子代理运行时状态聚合 — 将同一 agent 的完成源、取消令牌、进度跟踪器收拢为单一不可变记录，
    /// 消除原先 3 个 ConcurrentDictionary 分散维护同一 agent 状态的冗余拷贝。
    /// </summary>
    private sealed record AgentRuntimeState(
        TaskCompletionSource<JoinCode.Abstractions.Interfaces.AgentResult>? CompletionSource = null,
        ProgressTracker? ProgressTracker = null,
        CancellationTokenSource? BackgroundCts = null,
        AgentActivityHistory? ActivityHistory = null,
        string? FinalOutput = null,
        bool? IsSuccess = null,
        long? ExecutionTimeMs = null);

    private readonly AgentServiceDependencies _deps;
    private readonly JoinCode.Abstractions.Interfaces.IAgentNotificationQueue? _notificationQueue;
    private readonly RuntimeBundle _runtime = new();

    /// <summary>运行态聚合 — 运行时状态/计时器/到期通知/取消源/释放标记的单一持有者。</summary>
    private sealed class RuntimeBundle {
        /// <summary>运行时状态（CAS 字段）。</summary>
        public ImmutableHamT<AgentId, AgentRuntimeState> States = ImmutableHamT<AgentId, AgentRuntimeState>.Empty;
        /// <summary>启动计时器。</summary>
        public Coordinator.Core.Lifecycle.AgentStartTimer StartTimer { get; } = new();
        /// <summary>已通知到期集合。</summary>
        public ConcurrentDictionary<AgentId, byte> ExpiryNotified { get; } = new();
        /// <summary>到期阈值。</summary>
        public TimeSpan SubAgentExpiryThreshold { get; set; } = DefaultSubAgentExpiryThreshold;
        /// <summary>释放取消源。</summary>
        public CancellationTokenSource DisposeCts { get; } = new();
        /// <summary>释放标记（Interlocked）。</summary>
        public int Disposed;
    }

    private readonly IAgentLifecycleManager _lifecycleManager;
    private readonly JoinCode.Abstractions.Interfaces.IAgentDefinitionProvider _definitionProvider;
    private readonly JoinCode.Abstractions.Interfaces.IAgentRoleRegistry _roleRegistry;
    private readonly ILogger<AgentServiceImpl>? _logger;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IClockService _clock;
    private readonly Infrastructure.Pipeline.MiddlewarePipeline<UnifiedSpawnContext> _spawnPipeline;
    private readonly IAgentNameIndex _agentNameIndex;
    private readonly BackgroundTaskActor _backgroundTaskActor;
    private readonly ISubAgentSpawnPermit _spawnPermit;
    private readonly bool _ownsSpawnPermit;

    /// <summary>子代理到期提示的默认阈值 — 越过只提示主代理决策，执行层不自动终止（ADR 0172）</summary>
    private static readonly TimeSpan DefaultSubAgentExpiryThreshold = FeatureFlagCatalog.GetTimeSpan("AgentServiceImpl.DefaultSubAgentExpiryThresholdMs");

    /// <summary>已提示过到期的子代理 — 同一子代理只打扰主代理一次</summary>


    /// <summary>
    /// 子代理到期提示阈值 — 运行时长越过它时向主代理投递一次 <c>&lt;subagent-expired&gt;</c>，
    /// 把"继续等 / 暂停 / 终止"的选择权交给主代理；执行层**不会**因此终止子代理（ADR 0172）
    /// </summary>
    public TimeSpan SubAgentExpiryThreshold {
        get => _runtime.SubAgentExpiryThreshold;
        set => _runtime.SubAgentExpiryThreshold = value > TimeSpan.Zero ? value : DefaultSubAgentExpiryThreshold;
    }

    /// <summary>子代理完成时触发的事件，携带执行结果与统计信息</summary>
    public event EventHandler<JoinCode.Abstractions.Interfaces.AgentCompletedEventArgs>? AgentCompleted;

    /// <summary>
    /// 构造 AgentServiceImpl 实例，注入生命周期管理器、定义提供者、角色注册表、生成管道及可选依赖
    /// </summary>
    public AgentServiceImpl(
        IAgentLifecycleManager lifecycleManager,
        JoinCode.Abstractions.Interfaces.IAgentDefinitionProvider definitionProvider,
        JoinCode.Abstractions.Interfaces.IAgentRoleRegistry roleRegistry,
        Infrastructure.Pipeline.MiddlewarePipeline<UnifiedSpawnContext> spawnPipeline,
        AgentServiceDependencies? deps = null,
        JoinCode.Abstractions.Interfaces.IAgentNotificationQueue? notificationQueue = null,
        ILogger<AgentServiceImpl>? logger = null,
        ISubAgentContextAccessor? subAgentContextAccessor = null,
        IClockService? clock = null,
        ISubAgentSpawnPermit? spawnPermit = null) {
        _lifecycleManager = lifecycleManager ?? throw new ArgumentNullException(nameof(lifecycleManager));
        _definitionProvider = definitionProvider ?? throw new ArgumentNullException(nameof(definitionProvider));
        _roleRegistry = roleRegistry ?? throw new ArgumentNullException(nameof(roleRegistry));
        _spawnPipeline = spawnPipeline ?? throw new ArgumentNullException(nameof(spawnPipeline));
        _deps = deps ?? new AgentServiceDependencies();
        _notificationQueue = notificationQueue;
        _agentNameIndex = deps?.AgentNameIndex ?? new Coordinator.Core.Messaging.AgentNameIndex();
        _logger = logger;
        _subAgentContextAccessor = subAgentContextAccessor ?? new SubAgentContextAccessor();
        _clock = clock ?? SystemClockService.Instance;
        _ownsSpawnPermit = spawnPermit is null;
        _spawnPermit = spawnPermit ?? new Coordinator.SubAgentSpawnPermitPool(new SubAgentConcurrencyOptions());
        _backgroundTaskActor = new BackgroundTaskActor(logger, parallel: true);
    }

    /// <summary>
    /// 原子更新指定 agent 的运行时状态 — 无锁 CAS 循环，updater 接收当前状态返回新状态。
    /// 用 Interlocked.CompareExchange 而非 ImmutableInterlocked.Update,使 Roslyn IDE0044 分析器识别 ref 写入。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void UpdateRuntimeState(AgentId agentId, Func<AgentRuntimeState, AgentRuntimeState> updater) {
        while (true) {
            var snapshot = _runtime.States;
            var current = snapshot.TryGetValue(agentId, out var existing) ? existing : new AgentRuntimeState();
            var updated = snapshot.SetItem(agentId, updater(current));
            if (Interlocked.CompareExchange(ref _runtime.States, updated, snapshot) == snapshot) return;
        }
    }

    /// <summary>
    /// 读取指定 agent 的运行时状态快照 — 不可变引用，无需拷贝。
    /// </summary>
    private AgentRuntimeState? GetRuntimeState(AgentId agentId)
        => _runtime.States.TryGetValue(agentId, out var state) ? state : null;

    /// <summary>
    /// 子智能体初始化结果 — SpawnAgentAsync / RunAgentStreamAsync 共享
    /// </summary>
    private sealed record SubAgentInitResult(IAgent SubAgent, string SystemPrompt, JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition? Definition);

    /// <summary>
    /// 共享初始化流程 — 通过中间件管道执行: Definition → Prompt → Context → Hook → Mcp → Metadata → Transcript
    /// </summary>
    private async Task<SubAgentInitResult> InitializeSubAgentAsync(JoinCode.Abstractions.Interfaces.AgentSpawnOptions options, CancellationToken cancellationToken) {
        var context = new UnifiedSpawnContext {
            Task = options.Description,
            SpawnOptions = options,
            CancellationToken = cancellationToken,
        };

        await _spawnPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);

        if (context.Agent is null)
            throw new InvalidOperationException("[AGT008] 中间件管道未创建 Agent");

        StartWorkerPermissionResponseRouting(AgentId.From(context.Agent.ObjectId.UniqueId));
        UpdateRuntimeState(AgentId.From(context.Agent.ObjectId.UniqueId), s => s with { ProgressTracker = context.ProgressTracker, ActivityHistory = s.ActivityHistory ?? new AgentActivityHistory(_clock) });

        return new SubAgentInitResult(context.Agent, context.SystemPrompt, context.Definition);
    }

    /// <summary>
    /// 生成子代理并执行任务，返回代理信息；支持后台运行模式
    /// </summary>
    /// <param name="options">代理生成选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理信息，包含 ID、角色、状态等</returns>
    public async Task<JoinCode.Abstractions.Interfaces.AgentInfo> SpawnAgentAsync(JoinCode.Abstractions.Interfaces.AgentSpawnOptions options, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(options);

        var permit = await _spawnPermit.AcquireAsync(cancellationToken).ConfigureAwait(false);
        var handedOff = false;
        try {
            var init = await InitializeSubAgentAsync(options, cancellationToken).ConfigureAwait(false);

            var tcs = TcsFactory.Create<JoinCode.Abstractions.Interfaces.AgentResult>();
            UpdateRuntimeState(AgentId.From(init.SubAgent.ObjectId.UniqueId), s => s with { CompletionSource = tcs });
            _runtime.StartTimer.Record(AgentId.From(init.SubAgent.ObjectId.UniqueId), _clock.GetUtcNow());
            _deps.InputForwardQueue?.Register(AgentId.From(init.SubAgent.ObjectId.UniqueId));
            if (init.SubAgent is AgentBase agentBase) {
                if (_deps.InputForwardQueue is not null)
                    agentBase.Ports.InputForwardQueue = _deps.InputForwardQueue;
                if (_deps.OutputChannelManager is not null)
                    agentBase.Ports.OutputChannelManager = _deps.OutputChannelManager;
            }
            RegisterAgentNameIndex(init.SubAgent);

            var runInBackground = options.RunInBackground || (init.Definition?.IsBackground ?? false);

            if (runInBackground) {
                var backgroundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                UpdateRuntimeState(AgentId.From(init.SubAgent.ObjectId.UniqueId), s => s with { BackgroundCts = backgroundCts });

                handedOff = true;
                _backgroundTaskActor.Tell(new BackgroundTaskCommand($"RunBackgroundAgent-{AgentId.From(init.SubAgent.ObjectId.UniqueId)}", ct => RunBackgroundAgentAsync(init.SubAgent, tcs, ct, permit)));
                ScheduleSubAgentExpiryProbe(init.SubAgent);

                _logger?.LogInformation("[AgentServiceImpl] 后台代理 {AgentId} 已启动 (fire-and-forget)", AgentId.From(init.SubAgent.ObjectId.UniqueId));

                return MapToAgentInfo(init.SubAgent);
            }

            try {
                var lifecycleResult = await _lifecycleManager.ExecuteAsync(init.SubAgent, cancellationToken).ConfigureAwait(false);
                var agentResult = MapToResult(lifecycleResult);
                tcs.SetResult(agentResult);
                FireAgentCompleted(init.SubAgent, agentResult);
                return MapToAgentInfo(init.SubAgent, lifecycleResult);
            } catch (Exception ex) {
                GetRuntimeState(AgentId.From(init.SubAgent.ObjectId.UniqueId))?.CompletionSource?.TrySetException(ex);
                UpdateRuntimeState(AgentId.From(init.SubAgent.ObjectId.UniqueId), s => s with { CompletionSource = null });
                throw;
            } finally {
                // 同步任务结束即回收无变更 worktree（TASK346）
                if (JccFeatureFlags.WorktreeReclaimOnCompleteEnabled) {
                    await CleanupWorktreeIfNeededAsync(AgentId.From(init.SubAgent.ObjectId.UniqueId), CancellationToken.None).ConfigureAwait(false);
                }
            }
        } finally {
            if (!handedOff) permit.Dispose();
        }
    }

    /// <summary>
    /// 以流式方式运行代理，逐块产出 AgentStreamChunk；完成后聚合为最终结果
    /// </summary>
    /// <param name="options">代理生成选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理输出流的异步枚举</returns>
    public async IAsyncEnumerable<AgentStreamChunk> RunAgentStreamAsync(
        AgentSpawnOptions options, [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(options);

        using var permit = await _spawnPermit.AcquireAsync(cancellationToken).ConfigureAwait(false);
        var init = await InitializeSubAgentAsync(options, cancellationToken).ConfigureAwait(false);
        var agentId = AgentId.From(init.SubAgent.ObjectId.UniqueId);
        PrepareStreamingAgent(init, agentId);

        // 流式消费 SubAgent 的输出 — 对齐 TS for await (const message of runAgent(...))
        var responseBuilder = new StringBuilder();
        long? executionTimeMs = null;
        var succeeded = true;
        string? errorMessage = null;
        var activityHistory = GetRuntimeState(agentId)?.ActivityHistory;
        activityHistory?.Append(AgentActivityType.Started, options.Description ?? agentId.Value, "▶");

        try {
            await foreach (var chunk in init.SubAgent.ExecuteStreamAsync(cancellationToken).ConfigureAwait(false)) {
                // 收集内容用于最终结果
                if (chunk.Type == AgentStreamChunkType.Content && chunk.Content is not null) {
                    responseBuilder.Append(chunk.Content);
                } else if (chunk.Type == AgentStreamChunkType.Complete) {
                    executionTimeMs = chunk.ExecutionTimeMs;
                    // Complete 块的 Content 是最终输出，追加到响应
                    if (chunk.Content is not null) {
                        responseBuilder.Append(chunk.Content);
                    }
                } else if (chunk.Type == AgentStreamChunkType.Error) {
                    succeeded = false;
                    errorMessage = chunk.Content;
                }

                AppendChunkActivity(activityHistory, chunk);
                yield return chunk;
            }

            // 设置完成源
            var agentResult = new JoinCode.Abstractions.Interfaces.AgentResult {
                AgentId = agentId,
                Success = succeeded,
                Output = succeeded ? responseBuilder.ToString() : string.Empty,
                Error = errorMessage,
                TokensUsed = init.SubAgent.Context?.TokenUsage.TotalTokens ?? 0
            };

            if (GetRuntimeState(agentId)?.CompletionSource is { } completionTcs) {
                completionTcs.SetResult(agentResult);
                UpdateRuntimeState(agentId, s => s with { CompletionSource = null });
            }

            FireAgentCompleted(init.SubAgent, agentResult);
        } finally {
            // 任务自然结束（含异常/提前弃枚举）即回收无变更 worktree，避免只靠进程退出兜底（TASK346）
            if (JccFeatureFlags.WorktreeReclaimOnCompleteEnabled) {
                await CleanupWorktreeIfNeededAsync(agentId, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>流式代理启动前的端口、计时与名称索引绑定</summary>
    private void PrepareStreamingAgent(SubAgentInitResult init, AgentId agentId) {
        _runtime.StartTimer.Record(agentId, _clock.GetUtcNow());
        _deps.InputForwardQueue?.Register(agentId);
        if (init.SubAgent is AgentBase agentBase) {
            if (_deps.InputForwardQueue is not null)
                agentBase.Ports.InputForwardQueue = _deps.InputForwardQueue;
            if (_deps.OutputChannelManager is not null)
                agentBase.Ports.OutputChannelManager = _deps.OutputChannelManager;
        }
        RegisterAgentNameIndex(init.SubAgent);
    }

    /// <summary>
    /// 等待指定代理完成并返回其执行结果
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理执行结果</returns>
    public async Task<JoinCode.Abstractions.Interfaces.AgentResult> WaitForAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));

        if (GetRuntimeState(agentId)?.CompletionSource is { } waitTcs) {
            return await waitTcs.Task.ConfigureAwait(false);
        }

        var result = await _lifecycleManager.GetResultAsync(agentId, cancellationToken).ConfigureAwait(false);

        if (result is null) {
            return new JoinCode.Abstractions.Interfaces.AgentResult {
                AgentId = agentId,
                Success = false,
                Output = string.Empty,
                Error = "Agent result not found"
            };
        }

        return MapToResult(result);
    }

    /// <summary>
    /// 获取指定代理的当前信息
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理信息；代理不存在时返回 null</returns>
    public async Task<JoinCode.Abstractions.Interfaces.AgentInfo?> GetAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));

        var subAgent = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);

        return subAgent is null ? null : MapToAgentInfo(subAgent);
    }

    /// <summary>
    /// 停止指定代理，清理关联的 MCP 服务器与 worktree
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否成功取消</returns>
    public async Task<bool> StopAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));

        if (GetRuntimeState(agentId)?.BackgroundCts is { } backgroundCts) {
            await backgroundCts.CancelAsync().ConfigureAwait(false);
            backgroundCts.Dispose();
            UpdateRuntimeState(agentId, s => s with { BackgroundCts = null });
        }

        await CleanupMcpServersIfNeededAsync(agentId, cancellationToken).ConfigureAwait(false);

        return await _lifecycleManager.CancelAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 终止子代理时清理 worktree — 修复原先遗漏导致 worktree 静默残留（磁盘泄漏）。
    /// worktree 中有未提交变更时保留并记录 reason，无变更时移除。对齐 ForkExecutionMiddleware 的清理策略。
    /// </summary>
    private async Task CleanupWorktreeIfNeededAsync(AgentId agentId, CancellationToken cancellationToken) {
        if (_deps.WorktreeManager is null) return;

        try {
            var cleanupDetail = await _deps.WorktreeManager.CleanupWorktreeAsync(agentId, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (cleanupDetail.Kept) {
                _logger?.LogInformation("Agent {AgentId} worktree kept: {Path} (reason: {Reason})",
                    agentId, cleanupDetail.WorktreePath, cleanupDetail.Reason);
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "Agent {AgentId} worktree cleanup failed", agentId);
        }
    }

    /// <summary>
    /// 获取所有正在运行的代理 — 委托到 IAgentLifecycleManager
    /// </summary>
    public async Task<IEnumerable<RunningAgentInfo>> GetRunningAgentsAsync(CancellationToken cancellationToken = default) {
        var agents = await _lifecycleManager.GetRunningAgentsAsync(cancellationToken).ConfigureAwait(false);
        return agents.Select(EnrichWithActivityState);
    }

    /// <summary>
    /// 用 _runtime.States 中的活动历史/最终输出/成功标志/执行时长填充 RunningAgentInfo — O(1) 无锁读取
    /// </summary>
    private RunningAgentInfo EnrichWithActivityState(RunningAgentInfo info) {
        var state = GetRuntimeState(AgentId.From(info.Id));
        if (state is null) return info;
        return info with {
            Activities = state.ActivityHistory?.Snapshot() ?? Array.Empty<JoinCode.Abstractions.Interfaces.AgentActivityEntry>(),
            LastActivityText = state.ActivityHistory?.LastActivityText(),
            FinalOutput = state.FinalOutput,
            IsSuccess = state.IsSuccess,
            ExecutionTimeMs = state.ExecutionTimeMs,
        };
    }

    /// <summary>
    /// 按 ID 获取运行中的代理 — 委托到 IAgentLifecycleManager，O(1) 字典查找
    /// </summary>
    public async Task<RunningAgentInfo?> GetRunningAgentByIdAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        var info = await _lifecycleManager.GetRunningAgentByIdAsync(agentId, cancellationToken).ConfigureAwait(false);
        return info is null ? null : EnrichWithActivityState(info);
    }

    /// <summary>
    /// 按 ID 获取子代理活动历史 — 从 _runtime.States 读取 ActivityHistory 快照，O(1) 无锁
    /// </summary>
    public Task<IReadOnlyList<JoinCode.Abstractions.Interfaces.AgentActivityEntry>?> GetAgentActivityHistoryAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));
        var state = GetRuntimeState(agentId);
        return Task.FromResult(state?.ActivityHistory?.Snapshot());
    }

    /// <summary>
    /// 将流式 chunk 映射到活动历史条目并追加 — 无锁，null history 时无操作
    /// </summary>
    private static void AppendChunkActivity(AgentActivityHistory? history, AgentStreamChunk chunk) {
        if (history is null) return;
        switch (chunk.Type) {
            case AgentStreamChunkType.Content:
                if (chunk.Content is not null)
                    history.Append(AgentActivityType.Content, chunk.Content);
                break;
            case AgentStreamChunkType.Thinking:
            case AgentStreamChunkType.ThinkingStart:
            case AgentStreamChunkType.ThinkingEnd:
                if (chunk.ThinkingContent is not null)
                    history.Append(AgentActivityType.Thinking, chunk.ThinkingContent, "💡");
                break;
            case AgentStreamChunkType.ToolCallStart:
                history.Append(AgentActivityType.ToolCallStart, chunk.ToolName ?? "tool", "🔧", chunk.ToolCallId, chunk.ToolName);
                break;
            case AgentStreamChunkType.ToolCallEnd:
                history.Append(AgentActivityType.ToolCallEnd, chunk.ToolName ?? "tool", chunk.ToolResult?.IsError == true ? "✗" : "✓", chunk.ToolCallId, chunk.ToolName, chunk.ToolResult?.IsError == true);
                break;
            case AgentStreamChunkType.ToolProgress:
                if (chunk.Content is not null)
                    history.Append(AgentActivityType.ToolProgress, chunk.Content, null, chunk.ToolCallId, chunk.ToolName);
                break;
        }
    }

    /// <summary>
    /// 按名称查找运行中子代理的 ID — O(1) 字典查找
    /// 匹配键: DisplayName → Name → Description → Id（均精确匹配，大小写不敏感）
    /// </summary>
    public Task<AgentId?> FindAgentIdByNameAsync(string name, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Task.FromResult(_agentNameIndex.Find(name));
    }

    /// <summary>
    /// 获取指定子代理的 worktree 隔离目录 — 供 GUI 右键直达资源管理器；
    /// 未启用 worktree 隔离或代理不存在返回 null
    /// </summary>
    public async Task<string?> GetAgentWorktreePathAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));
        var agent = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
        return agent?.Options.WorktreePath;
    }

    /// <summary>
    /// 注册子代理名称索引 — Spawn 时调用，建立 name→agentId 的多键映射
    /// </summary>
    private void RegisterAgentNameIndex(IAgent subAgent) {
        _agentNameIndex.Register(AgentId.From(subAgent.ObjectId.UniqueId), subAgent.Descriptor.Name, subAgent.Descriptor.Task, subAgent.Options.DisplayName);
        _deps.OutputChannelManager?.Register(AgentId.From(subAgent.ObjectId.UniqueId), subAgent.Options.DisplayName ?? subAgent.Descriptor.Name);
    }

    /// <summary>
    /// 注销子代理名称索引 — 完成时调用，仅移除属于该 agentId 的键（同名子代理不误删）
    /// </summary>
    private void UnregisterAgentNameIndex(IAgent subAgent) {
        _agentNameIndex.Unregister(AgentId.From(subAgent.ObjectId.UniqueId), subAgent.Descriptor.Name, subAgent.Descriptor.Task, subAgent.Options.DisplayName);
        _deps.OutputChannelManager?.Unregister(AgentId.From(subAgent.ObjectId.UniqueId));
    }

    /// <summary>
    /// 获取指定代理的执行进度
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理进度；代理不存在时返回 null</returns>
    public Task<JoinCode.Abstractions.Interfaces.AgentProgress?> GetAgentProgressAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));

        if (GetRuntimeState(agentId)?.ProgressTracker is { } tracker)
            return Task.FromResult<JoinCode.Abstractions.Interfaces.AgentProgress?>(tracker.ToProgress());

        return Task.FromResult<JoinCode.Abstractions.Interfaces.AgentProgress?>(null);
    }

    /// <summary>
    /// 获取所有可用的代理类型信息，基于角色注册表
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理类型信息列表</returns>
    public Task<List<JoinCode.Abstractions.Interfaces.AgentTypeInfo>> GetAvailableAgentTypesAsync(CancellationToken cancellationToken = default) {
        var profiles = _roleRegistry.GetAllProfiles();

        var result = profiles.Select(p => new JoinCode.Abstractions.Interfaces.AgentTypeInfo {
            Name = p.DisplayId,
            Description = p.Description ?? p.WhenToUse,
            AvailableTools = p.AllowedTools?.ToList()
        }).ToList();

        return Task.FromResult(result);
    }

    /// <summary>
    /// 从历史会话恢复代理执行，加载对话记录并追加新提示继续运行
    /// </summary>
    /// <param name="options">代理恢复选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>恢复后代理的信息</returns>
    public async Task<JoinCode.Abstractions.Interfaces.AgentInfo> ResumeAgentAsync(JoinCode.Abstractions.Interfaces.AgentResumeOptions options, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(options);

        if (_deps.TranscriptService is null)
            throw new InvalidOperationException("[AGT009] IAgentTranscriptService 未注册，无法恢复代理");

        var sessionId = options.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);

        var (metadata, transcript) = await LoadResumeContextAsync(sessionId, options.AgentId, cancellationToken).ConfigureAwait(false);

        var chatHistory = TranscriptConverter.ToMessageListWithNewPrompt(transcript.ToList(), options.NewPrompt);
        var profile = metadata.Variant.HasValue || metadata.Role != default
            ? _roleRegistry.GetProfile(metadata.Role, metadata.Variant)
            : null;

        var isBackground = options.RunInBackground;
        var resumedAllowedTools = BackgroundExecutionPolicy.PreserveToolsExceptDenied(profile?.AllowedTools);
        var subOptions = new SubAgentOptions {
            Role = metadata.Role,
            Variant = metadata.Variant,
            AdditionalInstructions = options.NewPrompt,
            ModelName = metadata.ModelName ?? profile?.ModelName,
            Temperature = profile?.Temperature ?? 0.7f,
            DisplayName = metadata.Description ?? "Resumed Agent",
            SystemPrompt = null,
            // 后台恢复保留历史 profile 工具池，只剔除交互工具；profile 未记录工具集时回退后台默认白名单
            Tools = new ToolFilter {
                Allowed = isBackground
                    ? resumedAllowedTools.Count > 0 ? resumedAllowedTools : [.. BackgroundExecutionPolicy.AllowedTools]
                    : profile?.AllowedTools?.ToList() ?? [],
                Denied = JoinCode.Abstractions.Tools.ToolPermissionsManifest.LoadDefault().MergeSubAgentDenied(
                    isBackground
                        ? BackgroundExecutionPolicy.MergeDeniedTools(profile?.DisallowedTools)
                        : profile?.DisallowedTools?.ToList() ?? [])
            },
            InitialMessageList = chatHistory,
            PreloadSkills = profile?.Skills?.ToList() ?? [],
            PermissionMode = isBackground ? BackgroundExecutionPolicy.ModeValue : profile?.PermissionMode,
        };

        var description = $"Resume: {metadata.Description}";
        var subAgent = await _lifecycleManager.SpawnSubAgentAsync(description, subOptions, cancellationToken).ConfigureAwait(false);
        BindResumedAgentContext(subAgent, sessionId);
        await AppendResumeEntriesAsync(subAgent, options, cancellationToken).ConfigureAwait(false);

        var tcs = TcsFactory.Create<JoinCode.Abstractions.Interfaces.AgentResult>();
        UpdateRuntimeState(AgentId.From(subAgent.ObjectId.UniqueId), s => s with { CompletionSource = tcs });
        _runtime.StartTimer.Record(AgentId.From(subAgent.ObjectId.UniqueId), _clock.GetUtcNow());

        if (options.RunInBackground)
            return StartResumedAgentBackground(subAgent, tcs, cancellationToken, options.AgentId.Value);

        var result = await _lifecycleManager.ExecuteAsync(subAgent, cancellationToken).ConfigureAwait(false);
        var agentResult = MapToResult(result);
        tcs.SetResult(agentResult);
        FireAgentCompleted(subAgent, agentResult);
        return MapToAgentInfo(subAgent, result);
    }

    private async Task<(JoinCode.Abstractions.Interfaces.AgentMetadata Metadata, IEnumerable<JoinCode.Abstractions.LLM.Chat.TranscriptEntry> Transcript)> LoadResumeContextAsync(
        SessionId sessionId, AgentId agentId, CancellationToken cancellationToken) {
        var transcriptService = _deps.TranscriptService
            ?? throw new InvalidOperationException("[AGT009] IAgentTranscriptService 未注册，无法恢复代理");
        var metadata = await transcriptService.LoadMetadataAsync(sessionId, agentId, cancellationToken).ConfigureAwait(false);
        if (metadata is null)
            throw new InvalidOperationException($"[AGT015] 代理元数据不存在: {agentId}");

        var transcript = await transcriptService.LoadTranscriptAsync(sessionId, agentId, cancellationToken).ConfigureAwait(false);
        if (!transcript.Any())
            throw new InvalidOperationException($"[AGT016] 代理对话记录为空: {agentId}");
        return (metadata, transcript);
    }

    private void BindResumedAgentContext(IAgent subAgent, SessionId sessionId) {
        if (subAgent.Context is not null) {
            subAgent.Context.ParentAgentId = _subAgentContextAccessor.Current?.AgentId;
            subAgent.Context.SessionId = sessionId;
        }
    }

    private JoinCode.Abstractions.Interfaces.AgentInfo StartResumedAgentBackground(
        IAgent subAgent, TaskCompletionSource<JoinCode.Abstractions.Interfaces.AgentResult> tcs,
        CancellationToken cancellationToken, string originalAgentId) {
        var backgroundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        UpdateRuntimeState(AgentId.From(subAgent.ObjectId.UniqueId), s => s with { BackgroundCts = backgroundCts });
        _backgroundTaskActor.Tell(new BackgroundTaskCommand($"ResumeBackgroundAgent-{AgentId.From(subAgent.ObjectId.UniqueId)}", ct => RunBackgroundAgentAsync(subAgent, tcs, ct)));
        ScheduleSubAgentExpiryProbe(subAgent);
        _logger?.LogInformation("[AgentServiceImpl] 恢复的代理 {NewAgentId} 已启动 (从 {OriginalAgentId} 恢复)", AgentId.From(subAgent.ObjectId.UniqueId), originalAgentId);
        return MapToAgentInfo(subAgent);
    }

    private async Task AppendResumeEntriesAsync(
        IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResumeOptions options, CancellationToken cancellationToken) {
        await AppendTranscriptEntryAsync(AgentId.From(subAgent.ObjectId.UniqueId), "system", $"[RESUME from {options.AgentId}]", cancellationToken).ConfigureAwait(false);
        await AppendTranscriptEntryAsync(AgentId.From(subAgent.ObjectId.UniqueId), "user", options.NewPrompt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 批量从 transcript 恢复所有被中断的子代理 — 列出会话下所有子代理元数据，
    /// 过滤非运行中的，逐个从 transcript.jsonl 加载历史并重新 spawn（带历史）。
    /// </summary>
    public async Task<List<JoinCode.Abstractions.Interfaces.AgentInfo>> ResumeAllAgentsAsync(string resumePrompt, SessionId? sessionId = null, CancellationToken cancellationToken = default) {
        if (_deps.TranscriptService is null)
            throw new InvalidOperationException("[AGT009] IAgentTranscriptService 未注册，无法恢复代理");

        var currentSessionId = _subAgentContextAccessor.Current?.SessionId;
        var effectiveSessionId = sessionId is { IsEmpty: false } ? sessionId.Value
            : currentSessionId is { IsEmpty: false } ? currentSessionId.Value
            : global::JoinCode.Abstractions.Ids.SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);
        var allMetadata = await _deps.TranscriptService.ListMetadataAsync(effectiveSessionId, cancellationToken).ConfigureAwait(false);

        var runningAgents = await GetRunningAgentsAsync(cancellationToken).ConfigureAwait(false);
        var runningIds = new HashSet<string>(runningAgents.Select(a => a.Id), StringComparer.Ordinal);

        var toResume = allMetadata
            .Where(m => !runningIds.Contains(m.AgentId.Value))
            .Where(m => !IsCompletedStatus(m.Status))
            .ToList();

        if (toResume.Count == 0)
            return [];

        var resumed = new List<JoinCode.Abstractions.Interfaces.AgentInfo>();
        foreach (var meta in toResume) {
            try {
                var options = new JoinCode.Abstractions.Interfaces.AgentResumeOptions {
                    AgentId = meta.AgentId,
                    NewPrompt = resumePrompt,
                    SessionId = sessionId,
                    RunInBackground = true,
                };
                var info = await ResumeAgentAsync(options, cancellationToken).ConfigureAwait(false);
                resumed.Add(info);
                _logger?.LogInformation("[AgentServiceImpl] 从 transcript 恢复子代理 {AgentId} → 新代理 {NewAgentId}", meta.AgentId, info.Id);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[AgentServiceImpl] 恢复子代理 {AgentId} 失败", meta.AgentId);
            }
        }

        return resumed;
    }

    private static bool IsCompletedStatus(string? status) =>
        !string.IsNullOrEmpty(status) &&
        string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase);
}
