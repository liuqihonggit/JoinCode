namespace Services.SystemActuator;

/// <summary>
/// 系统执行器注册表 — 合并原 ShellCapabilityCache + ShellProviderFactory + ShellBackgroundTaskService
/// 按 Kind 查找执行器 + 统一管理跨执行器的后台任务
/// </summary>
public sealed partial class SystemActuatorRegistry : ISystemActuatorRegistry, IAsyncDisposable {
    private static volatile FrozenDictionary<SystemActuatorKind, Func<RegistryDeps, ISystemActuator>> _factories = FrozenDictionary<SystemActuatorKind, Func<RegistryDeps, ISystemActuator>>.Empty;
    private static volatile bool _factoriesLoaded;

    private readonly ILogger<SystemActuatorRegistry>? _logger;
    private readonly ITelemetryService? _telemetryService;
    private readonly IAgentNotificationQueue? _notificationQueue;
    private readonly IFileSystem _fs;
    private readonly ISandboxManager? _sandboxManager;
    private readonly IPreventSleepService? _preventSleepService;
    private readonly ShellExecutionConfig? _config;
    private readonly SessionToolMap? _toolMap;
    private readonly IAgentWaker? _agentWaker;
    private ImmutableHamT<TaskId, SystemActuatorBackgroundTaskEntry> _tasks = ImmutableHamT<TaskId, SystemActuatorBackgroundTaskEntry>.Empty;
    private int _disposed;

    /// <summary>
    /// 构造系统执行器注册表 — 注入文件系统、日志、沙箱、防休眠、执行配置、遥测与通知队列等依赖
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="sandboxManager">沙箱管理器</param>
    /// <param name="preventSleepService">防休眠服务</param>
    /// <param name="config">Shell 执行配置</param>
    /// <param name="telemetryService">遥测服务（用于记录后台任务指标）</param>
    /// <param name="notificationQueue">Agent 通知队列（用于推送任务完成通知）</param>
    /// <param name="toolMap">session 级别工具生命周期 map（ADR 0152，可选）</param>
    /// <param name="agentWaker">后台事件唤醒器（ADR 0172：后台任务结束叫醒空闲会话，可选）</param>
    public SystemActuatorRegistry(
        IFileSystem fs,
        ILogger<SystemActuatorRegistry>? logger = null,
        ISandboxManager? sandboxManager = null,
        IPreventSleepService? preventSleepService = null,
        ShellExecutionConfig? config = null,
        ITelemetryService? telemetryService = null,
        IAgentNotificationQueue? notificationQueue = null,
        SessionToolMap? toolMap = null,
        IAgentWaker? agentWaker = null) {
        _fs = fs;
        _agentWaker = agentWaker;
        _logger = logger;
        _sandboxManager = sandboxManager;
        _preventSleepService = preventSleepService;
        _config = config;
        _telemetryService = telemetryService;
        _notificationQueue = notificationQueue;
        _toolMap = toolMap;
    }

    /// <summary>
    /// 注册执行器工厂 — 应用启动时调用一次
    /// </summary>
    public static void RegisterFactories(
        IReadOnlyDictionary<SystemActuatorKind, Func<RegistryDeps, ISystemActuator>> factories) {
        _factories = factories.ToFrozenDictionary();
        _factoriesLoaded = true;
    }

    /// <inheritdoc />
    public ISystemActuator Get(SystemActuatorKind kind) {
        if (!_factoriesLoaded)
            throw new InvalidOperationException("SystemActuatorRegistry not initialized. Call RegisterFactories() first.");

        if (!_factories.TryGetValue(kind, out var factory))
            throw new InvalidOperationException($"No SystemActuator registered for {kind.Id}");

        var deps = new RegistryDeps(_fs, _logger, _sandboxManager, _preventSleepService, _config, _toolMap);
        return factory(deps);
    }

    /// <inheritdoc />
    public bool TryGet(SystemActuatorKind kind, [NotNullWhen(true)] out ISystemActuator? actuator) {
        if (!_factoriesLoaded || !_factories.TryGetValue(kind, out var factory)) {
            actuator = null;
            return false;
        }
        var deps = new RegistryDeps(_fs, _logger, _sandboxManager, _preventSleepService, _config, _toolMap);
        actuator = factory(deps);
        return true;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<SystemActuatorKind> RegisteredKinds
        => _factories.Keys;

    /// <inheritdoc />
    public IReadOnlyDictionary<SystemActuatorKind, SystemActuatorInfo> GetAllInfos() {
        if (!_factoriesLoaded)
            return FrozenDictionary<SystemActuatorKind, SystemActuatorInfo>.Empty;

        var deps = new RegistryDeps(_fs, _logger, _sandboxManager, _preventSleepService, _config, _toolMap);
        return _factories.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value(deps) is SystemActuatorBase sab
                ? new SystemActuatorInfo {
                    Kind = sab.Kind,
                    DisplayName = sab.DisplayName,
                    ShellPath = sab.ShellPath,
                    Version = sab.Version,
                }
                : new SystemActuatorInfo {
                    Kind = kvp.Key,
                    DisplayName = kvp.Key.DisplayName,
                    ShellPath = "",
                    Version = "unknown",
                });
    }

    #region 后台任务管理（原 ShellBackgroundTaskService）

    /// <inheritdoc />
    public Task<SystemActuatorBackgroundTaskInfo> RegisterContextAsync(
        ISystemActuatorCommandContext context,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default) {
        var entry = new SystemActuatorBackgroundTaskEntry {
            TaskId = context.TaskId,
            Command = context.Command,
            WorkingDirectory = workingDirectory,
            Status = TaskExecutionStatus.Running,
            CreatedAt = DateTime.UtcNow,
            StartedAt = DateTime.UtcNow,
            Context = context,
            // 注册发生在工具执行作用域内，AsyncLocal 有效 —— 唤醒要按会话寻址，必须在这里取
            SessionId = SubAgentContext.Current?.SessionId,
        };

        ImmutableInterlocked.Update(ref _tasks, d => d.SetItem(context.TaskId, entry));

        // ADR 0172: 转后台时前台 ResultTask 会立刻以"已后台化"完成，真实退出必须等 ExitTask，
        // 否则后台任务会被误判为"已完成"且拿不到真实退出码/输出
        var exitTask = context is SystemActuatorCommandContext concrete ? concrete.ExitTask : context.ResultTask;

        _ = exitTask.ContinueWith(t => OnTaskExited(entry, context, t), TaskScheduler.Default);

        _logger?.LogInformation("后台任务已注册: {TaskId}, 命令: {Command}", context.TaskId, context.Command);

        return Task.FromResult(ToInfo(entry));
    }

    /// <summary>统计并记录后台任务退出的终态（完成/取消/异常），并投递任务通知。</summary>
    private void OnTaskExited(SystemActuatorBackgroundTaskEntry entry, ISystemActuatorCommandContext context, Task<SystemActuatorExecutionResult> task) {
        try {
            var result = task.Result;

            entry.ExitCode = result.ExitCode;
            entry.CompletedAt = DateTime.UtcNow;

            if (result.ExitCode == 0) {
                entry.Status = TaskExecutionStatus.Completed;
            } else {
                entry.Status = TaskExecutionStatus.Failed;
                entry.ErrorMessage = result.ExitCode != 0
                    ? $"Process exited with code {result.ExitCode}"
                    : null;
            }

            _logger?.LogInformation(
                "后台任务 {TaskId} 完成，状态: {Status}, 退出码: {ExitCode}",
                entry.TaskId, entry.Status, entry.ExitCode);

            RecordBackgroundTaskMetrics(entry.Status.ToString(), result.ExitCode == 0);
            EnqueueTaskNotification(entry, context);
        } catch (AggregateException ae) when (ae.InnerException is OperationCanceledException) {
            entry.Status = TaskExecutionStatus.Cancelled;
            entry.CompletedAt = DateTime.UtcNow;
            RecordBackgroundTaskMetrics("cancelled", false);
            _logger?.LogInformation("后台任务被取消: {TaskId}", entry.TaskId);
            EnqueueTaskNotification(entry, context, "killed");
        } catch (Exception ex) {
            entry.Status = TaskExecutionStatus.Failed;
            entry.ErrorMessage = ex.Message;
            entry.CompletedAt = DateTime.UtcNow;
            RecordBackgroundTaskMetrics("error", false);
            _logger?.LogError(ex, "后台任务执行异常: {TaskId}", entry.TaskId);
            EnqueueTaskNotification(entry, context, "failed");
        }
    }

    /// <inheritdoc />
    public Task<SystemActuatorBackgroundTaskInfo?> GetTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        if (Volatile.Read(ref _tasks).TryGetValue(taskId, out var entry))
            return Task.FromResult<SystemActuatorBackgroundTaskInfo?>(ToInfo(entry));
        return Task.FromResult<SystemActuatorBackgroundTaskInfo?>(null);
    }

    /// <inheritdoc />
    public Task<List<SystemActuatorBackgroundTaskInfo>> ListTasksAsync(CancellationToken cancellationToken = default) {
        var infos = Volatile.Read(ref _tasks).Values
            .OrderByDescending(t => t.CreatedAt)
            .Select(ToInfo)
            .ToList();
        return Task.FromResult(infos);
    }

    /// <inheritdoc />
    public Task<bool> CancelTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        if (!Volatile.Read(ref _tasks).TryGetValue(taskId, out var entry)) return Task.FromResult(false);

        if (entry.Context is not null && BackgroundTaskStateTransitions.CanCancel(entry.Status)) {
            try { entry.Context.Kill(); } catch (Exception ex) { _logger?.LogDebug(ex, "杀死后台任务进程失败: {TaskId}", taskId); }
            // ADR 0172 观测：显式停止先摘除生命周期条目，避免进程随后退出被误记成"继续等"
            // ADR 0177：停止计数由 MarkExplicitStop 内部记一次，这里不再重复记（旧实现记两次）
            _toolMap?.MarkExplicitStop(taskId.Value);
        }

        entry.Status = TaskExecutionStatus.Cancelled;
        entry.CompletedAt = DateTime.UtcNow;

        _logger?.LogInformation("后台任务已取消: {TaskId}", taskId);
        return Task.FromResult(true);
    }

    /// <inheritdoc />
    public async Task<SystemActuatorBackgroundTaskInfo> WaitForTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        if (!Volatile.Read(ref _tasks).TryGetValue(taskId, out var entry))
            throw new InvalidOperationException($"Background task not found: {taskId}");

        while (BackgroundTaskStateTransitions.CanCancel(entry.Status)) {
            await Task.Delay(FeatureFlagCatalog.GetTimeSpan("SystemActuatorRegistry.DelayMs"), cancellationToken).ConfigureAwait(false);
        }

        return ToInfo(entry);
    }

    /// <inheritdoc />
    public Task<string> GetTaskOutputAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        if (Volatile.Read(ref _tasks).TryGetValue(taskId, out var entry))
            return Task.FromResult(BuildTaskOutput(entry));
        return Task.FromResult(string.Empty);
    }

    private string BuildTaskOutput(SystemActuatorBackgroundTaskEntry entry) {
        var output = new StringBuilder();
        if (entry.Context is not null) {
            var stdout = entry.Context.GetCurrentStdout();
            var stderr = entry.Context.GetCurrentStderr();
            if (!string.IsNullOrEmpty(stdout))
                output.AppendLine(stdout);
            AppendStderrIfPresent(output, stderr);
        } else if (!string.IsNullOrEmpty(entry.Stdout)) {
            output.AppendLine(entry.Stdout);
            AppendStderrIfPresent(output, entry.Stderr);
        }
        return output.ToString();
    }

    /// <inheritdoc />
    public Task<List<SystemActuatorBackgroundTaskInfo>> ListTasksForAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value);

        var infos = Volatile.Read(ref _tasks).Values
            .Where(t => t.AgentId == agentId)
            .OrderByDescending(t => t.CreatedAt)
            .Select(ToInfo)
            .ToList();

        return Task.FromResult(infos);
    }

    /// <inheritdoc />
    public async Task<int> CancelTasksForAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value);

        var agentTaskIds = Volatile.Read(ref _tasks).Values
            .Where(t => t.AgentId == agentId && BackgroundTaskStateTransitions.CanCancel(t.Status))
            .Select(t => t.TaskId)
            .ToList();

        var cancelledCount = 0;
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var taskId in agentTaskIds) {
            cancellationToken.ThrowIfCancellationRequested();
            try {
                if (await CancelTaskAsync(taskId, cancellationToken).ConfigureAwait(false))
                    cancelledCount++;
            } catch (OperationCanceledException) { throw; } catch (Exception ex) {
                _logger?.LogDebug(ex, "取消 Agent {AgentId} 的后台任务 {TaskId} 失败（继续取消其余任务）", agentId, taskId);
            }
        }

        if (cancelledCount > 0)
            _logger?.LogInformation("取消 Agent {AgentId} 的后台任务: {Count} 个", agentId, cancelledCount);

        return cancelledCount;
    }

    /// <inheritdoc />
    public Task<int> KillAllRunningAsync(CancellationToken cancellationToken = default) {
        var runningTasks = Volatile.Read(ref _tasks).Values
            .Where(t => BackgroundTaskStateTransitions.CanCancel(t.Status))
            .ToList();

        var killedCount = 0;
        foreach (var entry in runningTasks) {
            if (entry.Context is not null) {
                try { entry.Context.Kill(); } catch (Exception ex) { _logger?.LogDebug(ex, "杀死后台任务进程失败: {TaskId}", entry.TaskId); }
            }

            entry.Status = TaskExecutionStatus.Cancelled;
            entry.CompletedAt = DateTime.UtcNow;
            killedCount++;
        }

        if (killedCount > 0)
            _logger?.LogInformation("强制杀死全部运行中后台任务: {Count} 个", killedCount);

        return Task.FromResult(killedCount);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        foreach (var entry in Volatile.Read(ref _tasks).Values) {
            if (entry.Context is not null && BackgroundTaskStateTransitions.CanCancel(entry.Status)) {
                try { entry.Context.Kill(); } catch (Exception ex) { _logger?.LogDebug(ex, "DisposeAsync 时终止后台任务进程失败"); }
                await entry.Context.DisposeSafeAsync(_logger).ConfigureAwait(false);
            }
        }

        Interlocked.Exchange(ref _tasks, ImmutableHamT<TaskId, SystemActuatorBackgroundTaskEntry>.Empty);
    }

    #endregion

    #region 私有辅助

    private void RecordBackgroundTaskMetrics(string status, bool isSuccess)
        => _telemetryService?.RecordCount("systemactuator.background.count", new Dictionary<string, string> { ["status"] = status, ["success"] = isSuccess.ToString() }, description: "SystemActuator background task count");

    /// <summary>将 stderr 追加到输出缓冲区(非空时追加 [stderr] 标记 + 内容)</summary>
    private static void AppendStderrIfPresent(StringBuilder output, string? stderr) {
        if (!string.IsNullOrEmpty(stderr)) {
            output.AppendLine("[stderr]");
            output.AppendLine(stderr);
        }
    }

    /// <summary>
    /// 后台任务条目 → 对外信息 — 顺带补活跃口径（ADR 0177）
    /// <para>墙钟耗时在睡眠后会把 10 分钟说成 3 小时，面板不该拿它当"已运行"；
    /// 活跃时长只有 <see cref="SessionToolMap"/> 知道（它持有每条任务的活跃锚点），
    /// 没有登记（未接入活跃时钟）时保持零值，由展示层决定"不知道就不说"。</para>
    /// </summary>
    private SystemActuatorBackgroundTaskInfo ToInfo(SystemActuatorBackgroundTaskEntry entry) {
        var active = TimeSpan.Zero;
        var suspended = TimeSpan.Zero;
        if (_toolMap?.Get(entry.TaskId.Value) is { } lifecycle) {
            active = _toolMap.ActiveElapsed(lifecycle);
            var wall = DateTime.UtcNow - lifecycle.StartTime;
            suspended = wall > active ? wall - active : TimeSpan.Zero;
        }

        return new SystemActuatorBackgroundTaskInfo {
            TaskId = entry.TaskId,
            Command = entry.Command,
            Status = entry.Status,
            CreatedAt = entry.CreatedAt,
            StartedAt = entry.StartedAt,
            CompletedAt = entry.CompletedAt,
            Stdout = entry.Stdout,
            Stderr = entry.Stderr,
            ExitCode = entry.ExitCode,
            ErrorMessage = entry.ErrorMessage,
            WorkingDirectory = entry.WorkingDirectory,
            AgentId = entry.AgentId,
            ActiveElapsed = active,
            Suspended = suspended
        };
    }

    private void EnqueueTaskNotification(SystemActuatorBackgroundTaskEntry entry, ISystemActuatorCommandContext context, string? forcedStatus = null) {
        if (Interlocked.CompareExchange(ref entry.Notified, 1, 0) != 0) return;

        var status = forcedStatus ?? (entry.ExitCode == 0 ? "completed" : "failed");
        var description = entry.Command.Length > 80 ? string.Concat(entry.Command.AsSpan(0, 77), "...") : entry.Command;
        var summary = status == "killed"
            ? $"Background command \"{description}\" was killed"
            : $"Background command \"{description}\" {status} (exit code {entry.ExitCode})";

        var xml = $"""
            <task-notification>
            <task-id>{entry.TaskId}</task-id>
            <output-file>{context.OutputFilePath ?? ""}</output-file>
            <status>{status}</status>
            <summary>{summary}</summary>
            </task-notification>
            """;

        // DSG058：完成是事实 —— 带任务键入队；同键的进度/告警断言在入队时就地作废。
        _notificationQueue?.EnqueueNotice(entry.AgentId?.Value, xml, $"task:{entry.TaskId}", NoticeKind.Fact, entry.TaskId.Value);

        // ADR 0172: 到期交权后会话可能已经没有在途轮次，光入队等于没人看 —— 空闲时直接开轮叫醒主代理
        if (_agentWaker is { } waker && entry.SessionId is { IsEmpty: false } sessionId) {
            _ = SafeWakeAsync(waker, sessionId, xml);
        }

        _logger?.LogDebug("后台任务通知已入队: {TaskId}, 状态: {Status}", entry.TaskId, status);
    }

    /// <summary>
    /// 安全唤醒 — 唤醒失败不能影响任务完成路径
    /// </summary>
    /// <param name="waker">唤醒器</param>
    /// <param name="sessionId">目标会话</param>
    /// <param name="text">注入该轮的文本</param>
    private async Task SafeWakeAsync(IAgentWaker waker, SessionId sessionId, string text) {
        try {
            await waker.WakeAsync(sessionId, WakeReason.BackgroundTaskCompleted, text).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "后台任务完成唤醒失败: {SessionId}", sessionId);
        }
    }

    private class SystemActuatorBackgroundTaskEntry {
        /// <summary>获取任务 ID。</summary>
        public required TaskId TaskId { get; init; }
        /// <summary>获取命令文本。</summary>
        public required string Command { get; init; }
        /// <summary>获取或设置工作目录（可为 null）。</summary>
        public string? WorkingDirectory { get; init; }
        /// <summary>获取注册时所在会话（ADR 0172，后台完成唤醒按会话寻址，可为 null）。</summary>
        public SessionId? SessionId { get; init; }
        /// <summary>获取或设置代理 ID（可为 null）。</summary>
        public AgentId? AgentId { get; init; }
        /// <summary>获取或设置任务执行状态。</summary>
        public TaskExecutionStatus Status { get; set; }
        /// <summary>获取创建时间。</summary>
        public DateTime CreatedAt { get; init; }
        /// <summary>获取或设置启动时间（可为 null）。</summary>
        public DateTime? StartedAt { get; set; }
        /// <summary>获取或设置完成时间（可为 null）。</summary>
        public DateTime? CompletedAt { get; set; }
        /// <summary>获取或设置标准输出（可为 null）。</summary>
        public string? Stdout { get; set; }
        /// <summary>获取或设置标准错误（可为 null）。</summary>
        public string? Stderr { get; set; }
        /// <summary>获取或设置退出码（未执行时为 null）。</summary>
        public int? ExitCode { get; set; }
        /// <summary>获取或设置错误消息（可为 null）。</summary>
        public string? ErrorMessage { get; set; }
        public int Notified;

        /// <summary>获取或设置执行器命令上下文（可为 null）。</summary>
        public ISystemActuatorCommandContext? Context { get; set; }
    }

    #endregion
}

/// <summary>
/// 注册表依赖项 — 传递给工厂方法创建执行器实例
/// </summary>
/// <param name="FileSystem">文件系统抽象</param>
/// <param name="Logger">日志记录器</param>
/// <param name="SandboxManager">沙箱管理器</param>
/// <param name="PreventSleepService">防休眠服务</param>
/// <param name="Config">Shell 执行配置</param>
/// <param name="ToolMap">session 级别工具生命周期 map（ADR 0152，null 不注册工具生命周期）</param>
public sealed record RegistryDeps(
    IFileSystem FileSystem,
    ILogger? Logger,
    ISandboxManager? SandboxManager,
    IPreventSleepService? PreventSleepService,
    ShellExecutionConfig? Config,
    SessionToolMap? ToolMap = null);