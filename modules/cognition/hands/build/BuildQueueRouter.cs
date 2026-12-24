namespace Services.Build;

/// <summary>
/// 多 Worker 编译队列 — 用 RouterActor 管理多个 BuildWorker 并行编译。
/// <para>与 <see cref="BuildQueueService"/> 串行模式互补:多 Worker 模式适用于多仓库并行编译场景。</para>
/// <para>
/// 生产<b>不装配</b>（<c>resources/composition/services/misc_services.yaml</c> 只注册 <see cref="BuildQueueService"/>）：
/// 编译是单一执行通道，同仓库并行会被 <c>CrossProcessBuildLock</c> 串回去，多 Worker 只在"同时编多个仓库"时才有收益，
/// 而那个需求还不存在。启用前提是先证明多仓库并发成立，并让 workerCount 与锁粒度对齐；
/// 不要照旧注释手工改容器注册 —— 那等于绕过单一通道的保证（DSG059 §3.5）。
/// </para>
/// <para>Worker 崩溃时 RouterActor 自动重启(OneForOne 策略),不影响其他 Worker。</para>
/// </summary>
public sealed class BuildQueueRouter : BuildQueueBase {
    private readonly BuildQueueRouterActor _router;
    private readonly ConcurrentDictionary<BuildId, CancellationTokenSource> _cancelSources = new();
    private readonly ILogger<BuildQueueRouter>? _logger;

    /// <summary>
    /// 创建多 Worker 编译队列。
    /// </summary>
    /// <param name="actuatorRegistry">系统执行器注册表(获取 Bash 执行编译)</param>
    /// <param name="fs">文件系统抽象（跨进程构建锁定位 .git）</param>
    /// <param name="workerCount">Worker 数量(默认 2,建议等于 CPU 核心数)</param>
    /// <param name="preventSleepService">防睡眠服务(可选)</param>
    /// <param name="logger">日志(可选)</param>
    public static async Task<BuildQueueRouter> CreateAsync(
        ISystemActuatorRegistry actuatorRegistry,
        IFileSystem fs,
        int workerCount = 2,
        IPreventSleepService? preventSleepService = null,
        ILogger<BuildQueueRouter>? logger = null) {
        var router = new BuildQueueRouterActor();

        workerCount = Math.Max(1, workerCount);
        for (var i = 0; i < workerCount; i++) {
            var workerId = WorkerId.From($"build-worker-{i}");
            await router.AddWorkerAsync(workerId, _ => {
                var worker = new BuildWorker(
                    workerId, actuatorRegistry, fs, preventSleepService,
                    logger as ILogger);
                return new ValueTask<IAsyncDisposable>(worker);
            }).ConfigureAwait(false);
        }

        var instance = new BuildQueueRouter(router, logger);
        logger?.LogInformation("BuildQueueRouter initialized with {WorkerCount} workers", workerCount);
        return instance;
    }

    private BuildQueueRouter(
        BuildQueueRouterActor router,
        ILogger<BuildQueueRouter>? logger) {
        _router = router;
        _logger = logger;
    }

    /// <inheritdoc />
    public override async Task<BuildId> SubmitAsync(BuildRequest request, CancellationToken ct) {
        ThrowIfDisposed(nameof(BuildQueueRouter));

        var (entry, tcs) = CreateQueuedEntry(request);

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _cancelSources[entry.BuildId] = cts;

        try {
            _router.Route(
                new BuildWorker.ExecuteBuildCommand(entry, tcs, cts.Token),
                async (msg, worker) => {
                    if (worker is BuildWorker w)
                        await w.SubmitAsync(msg).ConfigureAwait(false);
                });
        } catch {
            _store.TryRemoveTcs(entry.BuildId, out var failedTcs);
            failedTcs?.TrySetCanceled();
            _cancelSources.TryRemove(entry.BuildId, out var failedCts);
            failedCts?.Dispose();
            throw;
        }

        _logger?.LogInformation("Build submitted to router: {BuildId}, command: {Command}",
            entry.BuildId, request.Command);

        return entry.BuildId;
    }

    /// <inheritdoc />
    public override Task<bool> CancelAsync(BuildId buildId, CancellationToken ct) {
        if (!_store.TryGetEntry(buildId, out var entry))
            return Task.FromResult(false);

        switch (entry.Status) {
            case BuildQueueEntryStatus.Queued:
            entry.Status = BuildQueueEntryStatus.Cancelled;
            entry.CompletedAt = DateTimeOffset.UtcNow;
            CompleteWithCancellation(buildId, entry);
            _logger?.LogInformation("Build cancelled (was queued): {BuildId}", buildId);
            return Task.FromResult(true);

            case BuildQueueEntryStatus.Building:
            entry.Status = BuildQueueEntryStatus.Cancelling;
            if (_cancelSources.TryGetValue(buildId, out var cts))
                cts.Cancel();
            _logger?.LogInformation("Build cancelling (was building): {BuildId}", buildId);
            return Task.FromResult(true);

            default:
            return Task.FromResult(false);
        }
    }

    /// <inheritdoc />
    public override BuildQueueStatus GetStatus() {
        var pendingCount = _store.GetAllEntries().Count(e => e.Status == BuildQueueEntryStatus.Queued);
        var buildingCount = _store.GetAllEntries().Count(e => e.Status == BuildQueueEntryStatus.Building);
        var currentBuild = _store.GetAllEntries().FirstOrDefault(e => e.Status == BuildQueueEntryStatus.Building);

        return new BuildQueueStatus {
            PendingCount = pendingCount,
            IsBuilding = buildingCount > 0,
            CurrentBuildId = currentBuild?.BuildId,
            CurrentBuildAgentId = currentBuild is null ? null : currentBuild.Request.AgentId,
            RecentBuilds = _store.GetAllEntries()
                .OrderByDescending(e => e.Request.SubmittedAt)
                .Take(10)
                .ToList()
        };
    }

    /// <inheritdoc />
    public override Task ClearCacheAsync(CancellationToken ct) {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        foreach (var cts in _cancelSources.Values)
            cts.Cancel();

        await _router.DisposeAsync().ConfigureAwait(false);

        _store.CancelAll();

        foreach (var cts in _cancelSources.Values)
            cts.Dispose();
        _cancelSources.Clear();
    }
}

/// <summary>RouterActor 暴露 public 构造函数</summary>
internal sealed class BuildQueueRouterActor : RouterActor<BuildWorker.ICommand> {
    public BuildQueueRouterActor() : base() { }
}

/// <summary>
/// 编译事件 — 编译开始/完成/取消/失败事件,通过 OutputAsync 流输出。
/// </summary>
internal sealed record BuildEvent(BuildId BuildId, WorkerId WorkerId, BuildQueueEntryStatus Status, string? Message = null);

/// <summary>
/// 编译 Worker — 单消费者 Actor,串行处理编译命令。
/// <para>每个 Worker 独立执行编译,不共享状态,崩溃时由 RouterActor 自动重启。</para>
/// <para>编译事件通过 OutputAsync 流输出。</para>
/// </summary>
internal sealed class BuildWorker : ActorBase<BuildWorker.ICommand, BuildEvent> {
    internal interface ICommand;

    internal sealed record ExecuteBuildCommand(
        BuildQueueEntry Entry,
        TaskCompletionSource<BuildQueueResult> Tcs,
        CancellationToken BuildCt) : ICommand;

    private readonly WorkerId _workerId;
    private readonly ISystemActuatorRegistry _actuatorRegistry;
    private readonly IFileSystem _fs;
    private readonly IPreventSleepService? _preventSleepService;
    private readonly ILogger? _logger;

    /// <summary>构造构建工作器。</summary>
    /// <param name="workerId">工作器 ID。</param>
    /// <param name="actuatorRegistry">系统执行器注册表。</param>
    /// <param name="fs">文件系统抽象（跨进程构建锁）。</param>
    /// <param name="preventSleepService">防止休眠服务（可选）。</param>
    /// <param name="logger">日志记录器（可选）。</param>
    public BuildWorker(
        WorkerId workerId,
        ISystemActuatorRegistry actuatorRegistry,
        IFileSystem fs,
        IPreventSleepService? preventSleepService = null,
        ILogger? logger = null)
        : base(ActorBackpressure.Build) {
        _workerId = workerId;
        _actuatorRegistry = actuatorRegistry;
        _fs = fs;
        _preventSleepService = preventSleepService;
        _logger = logger;
    }

    /// <summary>提交命令到工作器异步处理。</summary>
    /// <param name="command">要提交的命令。</param>
    public ValueTask SubmitAsync(ICommand command) { Tell(command); return ValueTask.CompletedTask; }

    protected override void Handle(ICommand command, CancellationToken ct) { RegisterInFlight(HandleAsyncImpl(command, ct).AsTask()); }
    private async ValueTask HandleAsyncImpl(ICommand command, CancellationToken ct) {
        if (command is not ExecuteBuildCommand(var entry, var tcs, var buildCt))
            return;

        // CancelAsync 可以在 worker 真正开跑前(Queued→Cancelled)把状态推进；
        // 迟到启动的 worker 不能把已取消状态覆写回 Building —— CI 慢调度下
        // 100ms 内 worker 未必启动，实测出现过 CancelAsync 返回 true 后
        // 紧接着 GetBuild 却读到 Building 的竞态。
        if (entry.Status is BuildQueueEntryStatus.Cancelling or BuildQueueEntryStatus.Cancelled) {
            entry.Status = BuildQueueEntryStatus.Cancelled;
            entry.CompletedAt = DateTimeOffset.UtcNow;
            tcs.TrySetResult(BuildQueueBase.CreateCancelledResult(entry, "Build was cancelled"));
            TryPublish(new BuildEvent(entry.BuildId, _workerId, BuildQueueEntryStatus.Cancelled));
            _logger?.LogInformation("Build {BuildId} was cancelled before worker started", entry.BuildId);
            return;
        }

        entry.Status = BuildQueueEntryStatus.Building;
        entry.StartedAt = DateTimeOffset.UtcNow;

        TryPublish(new BuildEvent(entry.BuildId, _workerId, BuildQueueEntryStatus.Building));
        _logger?.LogInformation("[{WorkerId}] Build {BuildId} started: {Command}",
            _workerId, entry.BuildId, entry.Request.Command);

        try {
            var result = await ExecuteBuildAsync(entry, buildCt).ConfigureAwait(false);
            entry.Result = result;
            entry.CompletedAt = DateTimeOffset.UtcNow;
            entry.Status = result.Cancelled
                ? BuildQueueEntryStatus.Cancelled
                : result.ExitCode == 0
                    ? BuildQueueEntryStatus.Completed
                    : BuildQueueEntryStatus.Failed;

            tcs.TrySetResult(result);
            TryPublish(new BuildEvent(entry.BuildId, _workerId, entry.Status, $"exit={result.ExitCode}"));
            _logger?.LogInformation("[{WorkerId}] Build {BuildId} completed: exit={ExitCode}",
                _workerId, entry.BuildId, result.ExitCode);
        } catch (OperationCanceledException) {
            entry.Status = BuildQueueEntryStatus.Cancelled;
            entry.CompletedAt = DateTimeOffset.UtcNow;
            tcs.TrySetResult(BuildQueueBase.CreateCancelledResult(entry, "Build was cancelled"));
            TryPublish(new BuildEvent(entry.BuildId, _workerId, BuildQueueEntryStatus.Cancelled));
            _logger?.LogInformation("[{WorkerId}] Build {BuildId} cancelled", _workerId, entry.BuildId);
        } catch (Exception ex) {
            entry.Status = BuildQueueEntryStatus.Failed;
            entry.CompletedAt = DateTimeOffset.UtcNow;
            tcs.TrySetResult(BuildQueueBase.CreateFailedResult(entry, ex));
            TryPublish(new BuildEvent(entry.BuildId, _workerId, BuildQueueEntryStatus.Failed, ex.Message));
            _logger?.LogError(ex, "[{WorkerId}] Build {BuildId} failed", _workerId, entry.BuildId);
        }
    }

    private async Task<BuildQueueResult> ExecuteBuildAsync(BuildQueueEntry entry, CancellationToken buildCt) {
        // 跨进程串行是编译队列的核心不变量（ADR 0025 决策 4）：串行模式在 BuildQueueService 里拿锁，
        // 多 Worker 模式若只在进程内串行，两个 jcc 进程照样并发全量编译 —— 互相清 artifacts/obj。
        await using var buildLock = new CrossProcessBuildLock(_fs, _logger);
        await buildLock.AcquireAsync(buildCt).ConfigureAwait(false);

        return await BuildQueueBase.ExecuteBuildCoreAsync(
            entry, _actuatorRegistry, _preventSleepService, _logger, buildCt,
            preferResultExecutionTime: true).ConfigureAwait(false);
    }
}