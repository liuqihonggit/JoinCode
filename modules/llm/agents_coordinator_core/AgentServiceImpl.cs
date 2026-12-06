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

    private readonly IAgentLifecycleManager _lifecycleManager;
    private readonly JoinCode.Abstractions.Interfaces.IAgentDefinitionProvider _definitionProvider;
    private readonly JoinCode.Abstractions.Interfaces.IAgentRoleRegistry _roleRegistry;
    private readonly JoinCode.Abstractions.Interfaces.IAgentTranscriptService? _transcriptService;
    private readonly IMailbox? _messageBroker;
    private readonly JoinCode.Abstractions.Interfaces.IAgentInputForwardQueue? _inputForwardQueue;
    private readonly JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? _outputChannelManager;
    private readonly ISwarmPermissionCallbackHandler? _permissionCallbackService;
    private readonly JoinCode.Abstractions.Interfaces.IAgentMcpServerManager? _mcpServerManager;
    private readonly JoinCode.Abstractions.Interfaces.IAgentWorktreeManager? _worktreeManager;
    private readonly JoinCode.Abstractions.Interfaces.IAgentNotificationQueue? _notificationQueue;
    private readonly JoinCode.Abstractions.Interfaces.IAgentWaker? _agentWaker;
    private readonly ILogger<AgentServiceImpl>? _logger;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IClockService _clock;
    private readonly Infrastructure.Pipeline.MiddlewarePipeline<UnifiedSpawnContext> _spawnPipeline;
    private volatile ImmutableHamT<string, AgentRuntimeState> _runtimeStates = ImmutableHamT<string, AgentRuntimeState>.Empty;
    private readonly Coordinator.Core.Lifecycle.AgentStartTimer _agentStartTimer = new();
    private readonly IAgentNameIndex _agentNameIndex;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly BackgroundTaskActor _backgroundTaskActor;
    private int _disposed;

    /// <summary>子代理到期提示的默认阈值 — 越过只提示主代理决策，执行层不自动终止（ADR 0172）</summary>
    private static readonly TimeSpan DefaultSubAgentExpiryThreshold = TimeSpan.FromMinutes(15);

    /// <summary>已提示过到期的子代理 — 同一子代理只打扰主代理一次</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _expiryNotified = new(StringComparer.Ordinal);

    private TimeSpan _subAgentExpiryThreshold = DefaultSubAgentExpiryThreshold;

    /// <summary>
    /// 子代理到期提示阈值 — 运行时长越过它时向主代理投递一次 <c>&lt;subagent-expired&gt;</c>，
    /// 把"继续等 / 暂停 / 终止"的选择权交给主代理；执行层**不会**因此终止子代理（ADR 0172）
    /// </summary>
    public TimeSpan SubAgentExpiryThreshold {
        get => _subAgentExpiryThreshold;
        set => _subAgentExpiryThreshold = value > TimeSpan.Zero ? value : DefaultSubAgentExpiryThreshold;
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
        IClockService? clock = null) {
        _lifecycleManager = lifecycleManager ?? throw new ArgumentNullException(nameof(lifecycleManager));
        _definitionProvider = definitionProvider ?? throw new ArgumentNullException(nameof(definitionProvider));
        _roleRegistry = roleRegistry ?? throw new ArgumentNullException(nameof(roleRegistry));
        _spawnPipeline = spawnPipeline ?? throw new ArgumentNullException(nameof(spawnPipeline));
        _transcriptService = deps?.TranscriptService;
        _messageBroker = deps?.MessageBroker;
        _inputForwardQueue = deps?.InputForwardQueue;
        _outputChannelManager = deps?.OutputChannelManager;
        _permissionCallbackService = deps?.PermissionCallbackService;
        _mcpServerManager = deps?.McpServerManager;
        _worktreeManager = deps?.WorktreeManager;
        _notificationQueue = notificationQueue;
        _agentWaker = deps?.AgentWaker;
        _agentNameIndex = deps?.AgentNameIndex ?? new Coordinator.Core.Messaging.AgentNameIndex();
        _logger = logger;
        _subAgentContextAccessor = subAgentContextAccessor ?? new SubAgentContextAccessor();
        _clock = clock ?? SystemClockService.Instance;
        _backgroundTaskActor = new BackgroundTaskActor(logger, parallel: true);
    }

    /// <summary>
    /// 原子更新指定 agent 的运行时状态 — 无锁 CAS 循环，updater 接收当前状态返回新状态。
    /// 用 Interlocked.CompareExchange 而非 ImmutableInterlocked.Update,使 Roslyn IDE0044 分析器识别 ref 写入。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void UpdateRuntimeState(string agentId, Func<AgentRuntimeState, AgentRuntimeState> updater) {
        while (true) {
            var snapshot = _runtimeStates;
            var current = snapshot.TryGetValue(agentId, out var existing) ? existing : new AgentRuntimeState();
            var updated = snapshot.SetItem(agentId, updater(current));
            if (Interlocked.CompareExchange(ref _runtimeStates, updated, snapshot) == snapshot) return;
        }
    }

    /// <summary>
    /// 读取指定 agent 的运行时状态快照 — 不可变引用，无需拷贝。
    /// </summary>
    private AgentRuntimeState? GetRuntimeState(string agentId)
        => _runtimeStates.TryGetValue(agentId, out var state) ? state : null;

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

        StartWorkerPermissionResponseRouting(context.Agent.ObjectId.UniqueId);
        UpdateRuntimeState(context.Agent.ObjectId.UniqueId, s => s with { ProgressTracker = context.ProgressTracker, ActivityHistory = s.ActivityHistory ?? new AgentActivityHistory(_clock) });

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

        var init = await InitializeSubAgentAsync(options, cancellationToken).ConfigureAwait(false);

        var tcs = new TaskCompletionSource<JoinCode.Abstractions.Interfaces.AgentResult>();
        UpdateRuntimeState(init.SubAgent.ObjectId.UniqueId, s => s with { CompletionSource = tcs });
        _agentStartTimer.Record(init.SubAgent.ObjectId.UniqueId, _clock.GetUtcNow());
        _inputForwardQueue?.Register(init.SubAgent.ObjectId.UniqueId);
        if (init.SubAgent is AgentBase agentBase) {
            if (_inputForwardQueue is not null)
                agentBase.Ports.InputForwardQueue = _inputForwardQueue;
            if (_outputChannelManager is not null)
                agentBase.Ports.OutputChannelManager = _outputChannelManager;
        }
        RegisterAgentNameIndex(init.SubAgent);

        var runInBackground = options.RunInBackground || (init.Definition?.IsBackground ?? false);

        if (runInBackground) {
            var backgroundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            UpdateRuntimeState(init.SubAgent.ObjectId.UniqueId, s => s with { BackgroundCts = backgroundCts });

            _backgroundTaskActor.Tell(new BackgroundTaskCommand($"RunBackgroundAgent-{init.SubAgent.ObjectId.UniqueId}", ct => RunBackgroundAgentAsync(init.SubAgent, tcs, ct)));
            ScheduleSubAgentExpiryProbe(init.SubAgent);

            _logger?.LogInformation("[AgentServiceImpl] 后台代理 {AgentId} 已启动 (fire-and-forget)", init.SubAgent.ObjectId.UniqueId);

            return MapToAgentInfo(init.SubAgent);
        }

        try {
            var lifecycleResult = await _lifecycleManager.ExecuteAsync(init.SubAgent, cancellationToken).ConfigureAwait(false);
            var agentResult = MapToResult(lifecycleResult);
            tcs.SetResult(agentResult);
            FireAgentCompleted(init.SubAgent, agentResult);
            return MapToAgentInfo(init.SubAgent, lifecycleResult);
        } catch (Exception ex) {
            GetRuntimeState(init.SubAgent.ObjectId.UniqueId)?.CompletionSource?.TrySetException(ex);
            UpdateRuntimeState(init.SubAgent.ObjectId.UniqueId, s => s with { CompletionSource = null });
            throw;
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

        var init = await InitializeSubAgentAsync(options, cancellationToken).ConfigureAwait(false);

        _agentStartTimer.Record(init.SubAgent.ObjectId.UniqueId, _clock.GetUtcNow());
        _inputForwardQueue?.Register(init.SubAgent.ObjectId.UniqueId);
        if (init.SubAgent is AgentBase agentBase) {
            if (_inputForwardQueue is not null)
                agentBase.Ports.InputForwardQueue = _inputForwardQueue;
            if (_outputChannelManager is not null)
                agentBase.Ports.OutputChannelManager = _outputChannelManager;
        }
        RegisterAgentNameIndex(init.SubAgent);

        // 流式消费 SubAgent 的输出 — 对齐 TS for await (const message of runAgent(...))
        var responseBuilder = new StringBuilder();
        long? executionTimeMs = null;
        var succeeded = true;
        string? errorMessage = null;
        var activityHistory = GetRuntimeState(init.SubAgent.ObjectId.UniqueId)?.ActivityHistory;
        activityHistory?.Append(AgentActivityType.Started, options.Description ?? init.SubAgent.ObjectId.UniqueId, "▶");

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
            AgentId = init.SubAgent.ObjectId.UniqueId,
            Success = succeeded,
            Output = succeeded ? responseBuilder.ToString() : string.Empty,
            Error = errorMessage
        };

        if (GetRuntimeState(init.SubAgent.ObjectId.UniqueId)?.CompletionSource is { } completionTcs) {
            completionTcs.SetResult(agentResult);
            UpdateRuntimeState(init.SubAgent.ObjectId.UniqueId, s => s with { CompletionSource = null });
        }

        FireAgentCompleted(init.SubAgent, agentResult);
    }

    /// <summary>
    /// 等待指定代理完成并返回其执行结果
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理执行结果</returns>
    public async Task<JoinCode.Abstractions.Interfaces.AgentResult> WaitForAgentAsync(string agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);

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
    public async Task<JoinCode.Abstractions.Interfaces.AgentInfo?> GetAgentAsync(string agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);

        var subAgent = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);

        return subAgent is null ? null : MapToAgentInfo(subAgent);
    }

    /// <summary>
    /// 停止指定代理，清理关联的 MCP 服务器与 worktree
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否成功取消</returns>
    public async Task<bool> StopAgentAsync(string agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);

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
    private async Task CleanupWorktreeIfNeededAsync(string agentId, CancellationToken cancellationToken) {
        if (_worktreeManager is null) return;

        try {
            var cleanupDetail = await _worktreeManager.CleanupWorktreeAsync(agentId, cancellationToken: cancellationToken).ConfigureAwait(false);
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
    /// 用 _runtimeStates 中的活动历史/最终输出/成功标志/执行时长填充 RunningAgentInfo — O(1) 无锁读取
    /// </summary>
    private RunningAgentInfo EnrichWithActivityState(RunningAgentInfo info) {
        var state = GetRuntimeState(info.Id);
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
    public async Task<RunningAgentInfo?> GetRunningAgentByIdAsync(string agentId, CancellationToken cancellationToken = default) {
        var info = await _lifecycleManager.GetRunningAgentByIdAsync(agentId, cancellationToken).ConfigureAwait(false);
        return info is null ? null : EnrichWithActivityState(info);
    }

    /// <summary>
    /// 按 ID 获取子代理活动历史 — 从 _runtimeStates 读取 ActivityHistory 快照，O(1) 无锁
    /// </summary>
    public Task<IReadOnlyList<JoinCode.Abstractions.Interfaces.AgentActivityEntry>?> GetAgentActivityHistoryAsync(string agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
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
    public Task<string?> FindAgentIdByNameAsync(string name, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Task.FromResult(_agentNameIndex.Find(name));
    }

    /// <summary>
    /// 获取指定子代理的 worktree 隔离目录 — 供 GUI 右键直达资源管理器；
    /// 未启用 worktree 隔离或代理不存在返回 null
    /// </summary>
    public async Task<string?> GetAgentWorktreePathAsync(string agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        var agent = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
        return agent?.Options.WorktreePath;
    }

    /// <summary>
    /// 注册子代理名称索引 — Spawn 时调用，建立 name→agentId 的多键映射
    /// </summary>
    private void RegisterAgentNameIndex(IAgent subAgent) {
        _agentNameIndex.Register(subAgent.ObjectId.UniqueId, subAgent.Descriptor.Name, subAgent.Descriptor.Task, subAgent.Options.DisplayName);
        _outputChannelManager?.Register(subAgent.ObjectId.UniqueId, subAgent.Options.DisplayName ?? subAgent.Descriptor.Name);
    }

    /// <summary>
    /// 注销子代理名称索引 — 完成时调用，仅移除属于该 agentId 的键（同名子代理不误删）
    /// </summary>
    private void UnregisterAgentNameIndex(IAgent subAgent) {
        _agentNameIndex.Unregister(subAgent.ObjectId.UniqueId, subAgent.Descriptor.Name, subAgent.Descriptor.Task, subAgent.Options.DisplayName);
        _outputChannelManager?.Unregister(subAgent.ObjectId.UniqueId);
    }

    /// <summary>
    /// 获取指定代理的执行进度
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理进度；代理不存在时返回 null</returns>
    public Task<JoinCode.Abstractions.Interfaces.AgentProgress?> GetAgentProgressAsync(string agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);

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

        if (_transcriptService is null)
            throw new InvalidOperationException("[AGT009] IAgentTranscriptService 未注册，无法恢复代理");

        var sessionId = options.SessionId ?? global::Core.Utils.SessionIdFactory.DefaultSessionId;

        var metadata = await _transcriptService.LoadMetadataAsync(sessionId, options.AgentId, cancellationToken).ConfigureAwait(false);
        if (metadata is null)
            throw new InvalidOperationException($"[AGT015] 代理元数据不存在: {options.AgentId}");

        var transcript = await _transcriptService.LoadTranscriptAsync(sessionId, options.AgentId, cancellationToken).ConfigureAwait(false);
        if (!transcript.Any())
            throw new InvalidOperationException($"[AGT016] 代理对话记录为空: {options.AgentId}");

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
            AllowedTools = isBackground
                ? resumedAllowedTools.Count > 0 ? resumedAllowedTools : [.. BackgroundExecutionPolicy.AllowedTools]
                : profile?.AllowedTools?.ToList() ?? [],
            DeniedTools = isBackground
                ? BackgroundExecutionPolicy.MergeDeniedTools(profile?.DisallowedTools)
                : profile?.DisallowedTools?.ToList() ?? [],
            InitialMessageList = chatHistory,
            PreloadSkills = profile?.Skills?.ToList() ?? [],
            PermissionMode = isBackground ? BackgroundExecutionPolicy.ModeValue : profile?.PermissionMode,
        };

        var description = $"Resume: {metadata.Description}";
        var subAgent = await _lifecycleManager.SpawnSubAgentAsync(description, subOptions, cancellationToken).ConfigureAwait(false);

        if (subAgent.Context is not null) {
            subAgent.Context.ParentAgentId = _subAgentContextAccessor.Current?.AgentId;
            subAgent.Context.SessionId = sessionId;
        }

        await AppendTranscriptEntryAsync(subAgent.ObjectId.UniqueId, "system", $"[RESUME from {options.AgentId}]", cancellationToken).ConfigureAwait(false);
        await AppendTranscriptEntryAsync(subAgent.ObjectId.UniqueId, "user", options.NewPrompt, cancellationToken).ConfigureAwait(false);

        var tcs = new TaskCompletionSource<JoinCode.Abstractions.Interfaces.AgentResult>();
        UpdateRuntimeState(subAgent.ObjectId.UniqueId, s => s with { CompletionSource = tcs });
        _agentStartTimer.Record(subAgent.ObjectId.UniqueId, _clock.GetUtcNow());

        if (options.RunInBackground) {
            var backgroundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            UpdateRuntimeState(subAgent.ObjectId.UniqueId, s => s with { BackgroundCts = backgroundCts });

            _backgroundTaskActor.Tell(new BackgroundTaskCommand($"ResumeBackgroundAgent-{subAgent.ObjectId.UniqueId}", ct => RunBackgroundAgentAsync(subAgent, tcs, ct)));
            ScheduleSubAgentExpiryProbe(subAgent);

            _logger?.LogInformation("[AgentServiceImpl] 恢复的代理 {NewAgentId} 已启动 (从 {OriginalAgentId} 恢复)", subAgent.ObjectId.UniqueId, options.AgentId);

            return MapToAgentInfo(subAgent);
        }

        var result = await _lifecycleManager.ExecuteAsync(subAgent, cancellationToken).ConfigureAwait(false);

        var agentResult = MapToResult(result);
        tcs.SetResult(agentResult);

        FireAgentCompleted(subAgent, agentResult);

        return MapToAgentInfo(subAgent, result);
    }

    /// <summary>
    /// 批量从 transcript 恢复所有被中断的子代理 — 列出会话下所有子代理元数据，
    /// 过滤非运行中的，逐个从 transcript.jsonl 加载历史并重新 spawn（带历史）。
    /// </summary>
    public async Task<List<JoinCode.Abstractions.Interfaces.AgentInfo>> ResumeAllAgentsAsync(string resumePrompt, string? sessionId = null, CancellationToken cancellationToken = default) {
        if (_transcriptService is null)
            throw new InvalidOperationException("[AGT009] IAgentTranscriptService 未注册，无法恢复代理");

        var currentSessionId = _subAgentContextAccessor.Current?.SessionId;
        var effectiveSessionId = !string.IsNullOrEmpty(sessionId) ? sessionId
            : !string.IsNullOrEmpty(currentSessionId) ? currentSessionId
            : global::Core.Utils.SessionIdFactory.DefaultSessionId;
        var allMetadata = await _transcriptService.ListMetadataAsync(effectiveSessionId, cancellationToken).ConfigureAwait(false);

        var runningAgents = await GetRunningAgentsAsync(cancellationToken).ConfigureAwait(false);
        var runningIds = new HashSet<string>(runningAgents.Select(a => a.Id), StringComparer.Ordinal);

        var toResume = allMetadata
            .Where(m => !runningIds.Contains(m.AgentId))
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

    /// <summary>
    /// 向指定代理发送消息，通过消息代理路由并记录到 transcript
    /// </summary>
    /// <param name="agentId">目标代理唯一标识</param>
    /// <param name="message">消息内容</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否发送成功</returns>
    public async Task<bool> SendMessageToAgentAsync(string agentId, string message, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        if (_messageBroker is null) {
            _logger?.LogWarning("[AgentServiceImpl] IMailbox 未注册，无法发送消息");
            return false;
        }

        var agentMessage = new CoordinatorAgentMessage {
            FromAgentId = "parent",
            ToAgentId = agentId,
            MessageType = "user_message",
            Content = message,
            // TASK063 steer — @子代理邮箱转发打断并发送：消息入邮箱同时请求目标代理打断当前轮
            //（用户语义：转发必须打断并提示，不躺着等下轮消费）
            InterruptAndSend = true
        };

        var sent = await _messageBroker.SendAsync(agentId, agentMessage, cancellationToken).ConfigureAwait(false);

        if (sent) {
            // 打断路由 — 运行中的代理实例直接 RequestSteer（chunk 循环检查点尽快收尾；
            // 未运行实例无轮可打断静默跳过 — 消息仍在邮箱等下轮消费）
            var target = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
            target?.RequestSteer();
            _logger?.LogInformation("[AgentServiceImpl] 消息已发送给代理 {AgentId}（steer 打断已请求）", agentId);
            await AppendTranscriptEntryAsync(agentId, "user", $"[MESSAGE] {message}", cancellationToken).ConfigureAwait(false);
        }

        return sent;
    }

    /// <summary>
    /// 将用户输入转发给运行中的子代理 — 用户在子代理运行期间追加的输入
    /// 消息入 IAgentInputForwardQueue，由子代理每轮 LLM 调用前主动 TryDrain 消费；
    /// TASK063 steer — 转发同时请求打断当前轮（对齐邮箱路径语义，两条转发链一致）
    /// </summary>
    public async Task<bool> ForwardUserInputToAgentAsync(string agentId, string userInput, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userInput);

        if (_inputForwardQueue is null) {
            _logger?.LogWarning("[AgentServiceImpl] IAgentInputForwardQueue 未注册，无法转发用户输入");
            return false;
        }

        await _inputForwardQueue.EnqueueAsync(agentId, userInput, cancellationToken).ConfigureAwait(false);

        // steer 打断路由 — 运行中实例打断当前轮（转发消息在检查点收尾后的下轮 TryDrain 消费）
        var target = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
        target?.RequestSteer();

        _logger?.LogInformation("[AgentServiceImpl] 用户输入已转发给子代理 {AgentId}（steer 打断已请求）", agentId);
        await AppendTranscriptEntryAsync(agentId, "user", $"[USER_FORWARD] {userInput}", cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// 向运行中的代理发送结构化消息 — 对齐 TS SendMessageTool 结构化消息路由
    /// 将结构化消息数据包装为 AgentMessage，通过 AgentMessageBroker 路由
    /// </summary>
    public async Task<bool> SendStructuredMessageAsync(string agentId, StructuredMessageData structuredData, string rawMessage, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);

        if (_messageBroker is null) {
            _logger?.LogWarning("[AgentServiceImpl] IMailbox 未注册，无法发送结构化消息");
            return false;
        }

        var messageType = structuredData.Type.ToValue();
        var agentMessage = new CoordinatorAgentMessage {
            FromAgentId = "parent",
            ToAgentId = agentId,
            MessageType = messageType,
            Content = rawMessage,
            StructuredType = structuredData.Type,
            RequestId = structuredData.RequestId,
            Payload = structuredData.Payload
        };

        var sent = await _messageBroker.SendAsync(agentId, agentMessage, cancellationToken).ConfigureAwait(false);

        if (sent) {
            _logger?.LogInformation("[AgentServiceImpl] 结构化消息({Type})已发送给代理 {AgentId}", messageType, agentId);
            await AppendTranscriptEntryAsync(agentId, "user", $"[{messageType.ToUpperInvariant()}] {rawMessage}", cancellationToken).ConfigureAwait(false);
        }

        return sent;
    }

    /// <summary>
    /// 获取指定代理接收到的所有消息
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理消息信息集合</returns>
    public async Task<IEnumerable<JoinCode.Abstractions.Interfaces.AgentMessageInfo>> GetAgentMessagesAsync(string agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);

        if (_messageBroker is null) {
            _logger?.LogWarning("[AgentServiceImpl] IMailbox 未注册，无法获取消息");
            return [];
        }

        var messages = new List<JoinCode.Abstractions.Interfaces.AgentMessageInfo>();

        await foreach (var msg in _messageBroker.ReceiveAsync(agentId, cancellationToken).ConfigureAwait(false)) {
            messages.Add(new JoinCode.Abstractions.Interfaces.AgentMessageInfo {
                FromAgentId = msg.FromAgentId,
                MessageType = msg.MessageType,
                Content = msg.Content,
                Timestamp = msg.Timestamp
            });
        }

        return messages;
    }

    private void StartWorkerPermissionResponseRouting(string agentId) {
        if (_messageBroker is null || _permissionCallbackService is null) return;

        try {
            _backgroundTaskActor.Tell(new BackgroundTaskCommand($"WorkerPermissionRouting-{agentId}", ct => RouteWorkerPermissionResponsesAsync(agentId, ct)));

            _logger?.LogDebug("[AgentServiceImpl] Worker 权限响应路由已启动: AgentId={AgentId}", agentId);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] 启动 Worker 权限响应路由失败: AgentId={AgentId}", agentId);
        }
    }

    private async Task RouteWorkerPermissionResponsesAsync(string agentId, CancellationToken ct) {
        if (_messageBroker is null || _permissionCallbackService is null) return;
        // ct 传入 ReceiveAsync — MailboxBase 底层 ReadAllAsync(ct) 随取消退出；
        // 漏传时无消息场景 Channel 读永不退出（E2E 实测 Host.DisposeAsync WhenAll 永挂 —
        // dumpasync 链：AgentServiceImpl.DisposeAsync → BackgroundTaskActor → 本循环）
        await foreach (var message in _messageBroker.ReceiveAsync(agentId, ct).ConfigureAwait(false)) {
            if (message.MessageType == SwarmPermissionMessageType.PermissionResponse.ToValue()) {
                await _permissionCallbackService.ProcessIncomingResponseMessageAsync(message).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 安排一次"子代理到期"探测 — 越过 <see cref="SubAgentExpiryThreshold"/> 时若仍在运行，
    /// 向主代理投递一次 <c>&lt;subagent-expired&gt;</c>（只在没有在途轮次时开轮）。
    /// <para>
    /// 这里**不终止**子代理：执行层的职责是把"还在跑、要不要继续"这个事实交回主代理，
    /// 由它决定继续等 / 暂停 / 终止（ADR 0172）。
    /// </para>
    /// </summary>
    private void ScheduleSubAgentExpiryProbe(IAgent subAgent) {
        if (_agentWaker is null) return;
        var sessionId = subAgent.Context?.SessionId;
        if (string.IsNullOrEmpty(sessionId)) return;

        var agentId = subAgent.ObjectId.UniqueId;
        var description = subAgent.Descriptor.Task;
        var threshold = SubAgentExpiryThreshold;
        _backgroundTaskActor.Tell(new BackgroundTaskCommand(
            $"SubAgentExpiry-{agentId}",
            ct => ProbeSubAgentExpiryAsync(agentId, description, sessionId, threshold, ct)));
    }

    /// <summary>到期探测主体 — 到点后先确认"仍在运行"，再投递一次；已结束/已提示过则静默返回</summary>
    private async Task ProbeSubAgentExpiryAsync(string agentId, string description, string sessionId, TimeSpan threshold, CancellationToken cancellationToken) {
        try {
            // ADR 0177: 阈值按活跃时长累计 — 睡眠/挂起期间不推进，
            // 否则合盖几小时后唤醒会立刻投一条"已运行 15m"的假到期。
            if (!await WaitActiveAsync(threshold, cancellationToken).ConfigureAwait(false))
                return;
        } catch (OperationCanceledException) {
            return;
        }

        if (!_expiryNotified.TryAdd(agentId, 0))
            return;

        try {
            // 已经结束就别打扰主代理 —— 完成事件那条通道会负责通知
            if (await GetRunningAgentByIdAsync(agentId, cancellationToken).ConfigureAwait(false) is null)
                return;

            await NotifySubAgentExpiredAsync(agentId, description, sessionId, threshold, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            // 服务释放中，无需提示
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "[AgentServiceImpl] 子代理到期提示投递失败 {AgentId}", agentId);
        }
    }

    /// <summary>
    /// 按活跃时长等待指定预算 — 睡眠/挂起期间不消耗（ADR 0177）
    /// <para>每片最长 30s，片间用 <see cref="ActiveRuntimeClock"/> 只累计真正被调度的时长。</para>
    /// </summary>
    /// <param name="budget">需要的活跃时长</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预算耗尽返回 true；被取消返回 false</returns>
    private static async Task<bool> WaitActiveAsync(TimeSpan budget, CancellationToken ct) {
        var clock = new ActiveRuntimeClock();
        var remaining = budget;
        var maxSlice = TimeSpan.FromSeconds(30);

        while (remaining > TimeSpan.Zero) {
            var slice = remaining < maxSlice ? remaining : maxSlice;
            try {
                await Task.Delay(slice, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                return false;
            }

            var before = clock.Active;
            clock.Advance(slice);
            remaining -= clock.Active - before;
        }

        return true;
    }

    /// <summary>
    /// 向主代理投递一次"子代理仍在运行"的到期事件 — 去重由探测点负责（<see cref="_expiryNotified"/>），
    /// 本方法只负责一次投递
    /// </summary>
    /// <param name="agentId">子代理 ID</param>
    /// <param name="description">任务描述</param>
    /// <param name="sessionId">所属会话</param>
    /// <param name="elapsed">已运行时长</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>投递成功（含已被冷却丢弃）返回 true；无唤醒器返回 false</returns>
    internal async Task<bool> NotifySubAgentExpiredAsync(string agentId, string description, string sessionId, TimeSpan elapsed, CancellationToken cancellationToken = default) {
        var waker = _agentWaker;
        if (waker is null)
            return false;

        JoinCode.Abstractions.Interfaces.BackgroundEventMetrics.RecordSubAgentExpired();
        var text = JoinCode.Abstractions.Interfaces.BackgroundEventTexts.SubAgentExpired(agentId, description, elapsed);
        var outcome = await waker.WakeAsync(sessionId, JoinCode.Abstractions.Interfaces.WakeReason.SubAgentExpired, text, cancellationToken).ConfigureAwait(false);
        _logger?.LogInformation("[AgentServiceImpl] 子代理 {AgentId} 越过 {Threshold} 仍在运行，已提示主代理决策（{Outcome}）",
            agentId, elapsed, outcome);
        return true;
    }

    private async Task RunBackgroundAgentAsync(IAgent subAgent, TaskCompletionSource<JoinCode.Abstractions.Interfaces.AgentResult> tcs, CancellationToken cancellationToken) {
        using var scope = subAgent.Context?.EnterScopeWithCwd(subAgent.Options.WorktreePath);
        try {
            var result = await _lifecycleManager.ExecuteAsync(subAgent, cancellationToken).ConfigureAwait(false);

            var agentResult = MapToResult(result);
            tcs.SetResult(agentResult);

            FireAgentCompleted(subAgent, agentResult);
        } catch (OperationCanceledException) {
            var agentResult = new JoinCode.Abstractions.Interfaces.AgentResult {
                AgentId = subAgent.ObjectId.UniqueId,
                Success = false,
                Output = string.Empty,
                Error = "Agent was cancelled"
            };
            tcs.SetResult(agentResult);

            FireAgentCompleted(subAgent, agentResult);
        } catch (Exception ex) {
            var agentResult = new JoinCode.Abstractions.Interfaces.AgentResult {
                AgentId = subAgent.ObjectId.UniqueId,
                Success = false,
                Output = string.Empty,
                Error = ex.Message
            };
            tcs.SetResult(agentResult);

            FireAgentCompleted(subAgent, agentResult);
        } finally {
            GetRuntimeState(subAgent.ObjectId.UniqueId)?.BackgroundCts?.Dispose();
            UpdateRuntimeState(subAgent.ObjectId.UniqueId, s => s with { BackgroundCts = null });
        }
    }

    private void FireAgentCompleted(IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result) {
        try {
            _expiryNotified.TryRemove(subAgent.ObjectId.UniqueId, out _);
            _inputForwardQueue?.Unregister(subAgent.ObjectId.UniqueId);
            UnregisterAgentNameIndex(subAgent);
            var status = result.Success ? AgentStatus.Completed : AgentStatus.Failed;

            var runtimeState = GetRuntimeState(subAgent.ObjectId.UniqueId);
            if (runtimeState?.ProgressTracker is { } tracker && subAgent.Context is not null)
                tracker.RecordTokenUsage(subAgent.Context.TokenUsage.TotalTokens);

            var durationMs = _agentStartTimer.TryRemoveDurationMs(subAgent.ObjectId.UniqueId, _clock.GetUtcNow());

            UpdateRuntimeState(subAgent.ObjectId.UniqueId, s => s with {
                FinalOutput = result.Output,
                IsSuccess = result.Success,
                ExecutionTimeMs = durationMs,
            });
            runtimeState?.ActivityHistory?.Append(AgentActivityType.Finished, result.Success ? "✓ 完成" : $"✗ {result.Error}", result.Success ? "✓" : "✗", isError: !result.Success);

            var toolUseCount = runtimeState?.ProgressTracker?.ToolUseCount;
            var tokenCount = subAgent.Context?.TokenUsage.TotalTokens;

            AgentCompleted?.Invoke(this, new JoinCode.Abstractions.Interfaces.AgentCompletedEventArgs {
                AgentId = subAgent.ObjectId.UniqueId,
                Status = status,
                Description = subAgent.Descriptor.Task,
                Output = result.Output,
                Error = result.Error,
                ExecutionTimeMs = durationMs,
                Role = subAgent.Options.Role,
                Variant = subAgent.Options.Variant,
                ToolUseId = null,
                WorktreePath = subAgent.Options.WorktreePath,
                WorktreeBranch = subAgent.Options.WorktreeBranch,
                ToolUseCount = toolUseCount,
                TokenCount = tokenCount
            });

            var notification = new JoinCode.Abstractions.Interfaces.AgentTaskNotification {
                TaskId = subAgent.ObjectId.UniqueId,
                Status = status.ToValue(),
                Description = subAgent.Descriptor.Task,
                ToolUseId = null,
                Output = result.Success ? result.Output : null,
                Error = result.Success ? null : result.Error,
                ExecutionTimeMs = durationMs,
                Role = subAgent.Options.Role,
                Variant = subAgent.Options.Variant,
                ToolUseCount = toolUseCount,
                TokenCount = tokenCount,
                WorktreePath = subAgent.Options.WorktreePath,
                WorktreeBranch = subAgent.Options.WorktreeBranch
            };

            _notificationQueue?.Enqueue(subAgent.Context?.ParentAgentId, notification.ToXml());

            // ADR 0171: 后台完成事件在会话空闲时开一轮唤醒宿主；轮次在跑时由步首排空消费，
            // AgentWaker 会返回 RunningNoop 而不重复投递。投递走后台 actor，不阻塞完成路径。
            var wakeSessionId = subAgent.Context?.SessionId;
            var waker = _agentWaker;
            if (waker is not null && !string.IsNullOrEmpty(wakeSessionId)) {
                var wakeReason = result.Success
                    ? JoinCode.Abstractions.Interfaces.WakeReason.AgentCompleted
                    : JoinCode.Abstractions.Interfaces.WakeReason.AgentFailed;
                var wakeText = notification.ToXml();
                _backgroundTaskActor.Tell(new BackgroundTaskCommand(
                    $"WakeHost-{subAgent.ObjectId.UniqueId}",
                    ct => waker.WakeAsync(wakeSessionId, wakeReason, wakeText, ct)));
            }

            CancellationToken persistToken;
            try {
                persistToken = _disposeCts.IsCancellationRequested ? CancellationToken.None : _disposeCts.Token;
            } catch (ObjectDisposedException) {
                persistToken = CancellationToken.None;
            }
            _backgroundTaskActor.Tell(new BackgroundTaskCommand($"PersistCompletion-{subAgent.ObjectId.UniqueId}", ct => PersistCompletionAsync(subAgent, result, status, ct)));
        } catch (Exception ex) {
            _logger?.LogError(ex, "[AgentServiceImpl] 触发AgentCompleted事件失败: {AgentId}", subAgent.ObjectId.UniqueId);
        }
    }

    private async Task PersistCompletionAsync(IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result, AgentStatus status, CancellationToken cancellationToken) {
        if (_transcriptService is null) return;

        try {
            var role = result.Success ? "assistant" : "error";
            var content = result.Success ? result.Output : $"ERROR: {result.Error}";
            await AppendTranscriptEntryAsync(subAgent.ObjectId.UniqueId, role, content, cancellationToken).ConfigureAwait(false);

            var durationMs = _agentStartTimer.TryRemoveDurationMs(subAgent.ObjectId.UniqueId, _clock.GetUtcNow());

            await _transcriptService.SaveMetadataAsync(SubAgentContext.Current?.SessionId ?? SessionIdFactory.DefaultSessionId, new JoinCode.Abstractions.Interfaces.AgentMetadata {
                AgentId = subAgent.ObjectId.UniqueId,
                AgentType = subAgent.Options.Variant?.ToValue() ?? subAgent.Options.Role.ToValue(),
                Description = subAgent.Descriptor.Task,
                WorktreePath = subAgent.Options.WorktreePath,
                ModelName = subAgent.Options.ModelName,
                CompletedAt = _clock.GetUtcNow(),
                Status = status.ToValue(),
                ErrorMessage = result.Success ? null : result.Error,
                DurationMs = durationMs
            }, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) { } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] 持久化代理完成记录失败: {AgentId}", subAgent.ObjectId.UniqueId);
        }
    }

    private async Task CleanupMcpServersIfNeededAsync(string agentId, CancellationToken cancellationToken) {
        if (_mcpServerManager is null) return;

        try {
            await _mcpServerManager.CleanupAgentMcpServersAsync(agentId, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] Agent {AgentId} MCP 服务器清理失败", agentId);
        }
    }

    private async Task AppendTranscriptEntryAsync(string agentId, string role, string content, CancellationToken cancellationToken = default) {
        if (_transcriptService is null) return;

        try {
            await _transcriptService.AppendEntryAsync(SubAgentContext.Current?.SessionId ?? SessionIdFactory.DefaultSessionId, agentId, new TranscriptEntry {
                SessionId = SubAgentContext.Current?.SessionId ?? SessionIdFactory.DefaultSessionId,
                Role = role,
                Content = content,
                Timestamp = _clock.GetUtcNow(),
                AgentId = agentId,
                IsSidechain = true
            }, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] 写入代理Transcript失败: {AgentId}", agentId);
        }
    }

    private static JoinCode.Abstractions.Interfaces.AgentInfo MapToAgentInfo(IAgent subAgent, SubAgentResult? result = null) {
        return new JoinCode.Abstractions.Interfaces.AgentInfo {
            Id = subAgent.ObjectId.UniqueId,
            Description = subAgent.Descriptor.Task,
            Role = subAgent.Options.Role,
            Variant = subAgent.Options.Variant,
            Status = subAgent.Status.ToAgentStatus(),
            StartedAt = subAgent.StartedAt,
            CompletedAt = subAgent.CompletedAt,
            Output = result?.Output
        };
    }

    private static JoinCode.Abstractions.Interfaces.AgentResult MapToResult(SubAgentResult result) {
        return new JoinCode.Abstractions.Interfaces.AgentResult {
            AgentId = result.AgentId,
            Success = result.IsSuccess,
            Output = result.Output,
            Error = result.Error
        };
    }

    /// <summary>异步释放资源 — 取消活动任务、清理 worktree、释放服务锁与依赖句柄</summary>
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _disposeCts.CancelAndDisposeSafe(_logger);
        await _backgroundTaskActor.DisposeAsync().ConfigureAwait(false);

        if (_worktreeManager is not null) {
            try {
                var sessions = await _worktreeManager.GetAllWorktreeSessionsAsync(CancellationToken.None).ConfigureAwait(false);
                foreach (var agentId in sessions.Keys) {
                    try {
                        await _worktreeManager.CleanupWorktreeAsync(agentId, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                    } catch (Exception ex) {
                        _logger?.LogDebug(ex, "OnDispose 清理 worktree {AgentId} 失败", agentId);
                    }
                }
            } catch (Exception ex) {
                _logger?.LogDebug(ex, "OnDispose 获取 worktree sessions 失败");
            }
        }

        foreach (var kvp in _runtimeStates) {
            kvp.Value.BackgroundCts?.Cancel();
            kvp.Value.BackgroundCts?.Dispose();
        }
        while (true) {
            var current = _runtimeStates;
            if (Interlocked.CompareExchange(ref _runtimeStates, ImmutableHamT<string, AgentRuntimeState>.Empty, current) == current) break;
        }
        await base.DisposeAsync().ConfigureAwait(false);
    }
}