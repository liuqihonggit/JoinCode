namespace McpToolRegistry;

/// <summary>
/// 远程 MCP 客户端管理器 — 管理远程客户端的注册、注销、同步、重连等生命周期，并通过中间件管道编排同步流程
/// </summary>
public sealed partial class RemoteClientManager : IRemoteClientManager {
    private static readonly int MaxReconnectAttempts = FeatureFlagCatalog.GetInt("RemoteClientManager.MaxReconnectAttempts"); // yaml默认 5
    private static readonly int InitialBackoffMs = FeatureFlagCatalog.GetInt("RemoteClientManager.InitialBackoffMs"); // yaml默认 2000
    private static readonly int MaxBackoffMs = FeatureFlagCatalog.GetInt("RemoteClientManager.MaxBackoffMs"); // yaml默认 300000

    private readonly RemoteClientRegistry _clients;
    private readonly RemoteToolSpecCache _toolSpecCache;
    private readonly RemoteReconnectCtsRegistry _reconnectCts;
    private readonly IToolRegistry _toolRegistry;
    private readonly ILogger<RemoteClientManager> _logger;
    private readonly McpReconnectAcceptLevel _acceptLevel;
    private readonly MiddlewarePipeline<RemoteSyncContext>? _syncPipeline;
    private readonly INetworkConnectivityService? _networkService;
    private readonly ConcurrentDictionary<ClientId, ClientEventSubscription> _clientHandlers = new();
    private readonly FireAndForgetTracker _fft = new();
    private int _disposed;

    /// <summary>单个远程客户端的事件订阅封装 — 字段持有订阅凭证,Dispose 中取消订阅</summary>
    private sealed class ClientEventSubscription {
        private readonly IDisposable _notificationSubscription;
        private readonly IDisposable _connectionSubscription;

        /// <summary>构造订阅封装 — 订阅 client 的通知与连接丢失事件</summary>
        public ClientEventSubscription(
            IMcpClient client,
            ClientId clientId,
            RemoteClientManager owner) {
            _notificationSubscription = JoinCode.Abstractions.Mcp.Client.McpClientSubscriptions.SubscribeNotificationReceived(
                client, (_, args) => owner.OnClientNotificationReceived(clientId, args));
            _connectionSubscription = JoinCode.Abstractions.Mcp.Client.McpClientSubscriptions.SubscribeConnectionLost(
                client, (_, args) => owner.OnClientConnectionLost(clientId, args));
        }

        /// <summary>取消订阅 client 的事件</summary>
        public void Dispose() {
            _notificationSubscription.Dispose();
            _connectionSubscription.Dispose();
        }
    }

    /// <summary>工具列表变更通知事件</summary>
    public event EventHandler<ToolsListChangedEventArgs>? ToolsListChanged;
    /// <summary>资源列表变更通知事件</summary>
    public event EventHandler<ResourcesListChangedEventArgs>? ResourcesListChanged;
    /// <summary>提示模板列表变更通知事件</summary>
    public event EventHandler<PromptsListChangedEventArgs>? PromptsListChanged;

    /// <summary>
    /// 引导完成通知事件 — 当 MCP 服务器发送 notifications/elicitation_complete 通知时触发
    /// </summary>
    public event EventHandler<ElicitationCompleteEventArgs>? ElicitationCompleteReceived;

    /// <summary>
    /// 初始化 <see cref="RemoteClientManager"/> 实例
    /// </summary>
    /// <param name="toolRegistry">工具注册表</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="loggerFactory">日志工厂（可选，用于管道日志作用域）</param>
    /// <param name="acceptLevel">重连接受级别（默认 IdentityOnly）</param>
    /// <param name="syncMiddlewares">同步中间件集合（可选）</param>
    /// <param name="clock">时钟服务（可选，默认系统时钟）</param>
    /// <param name="networkService">网络连通性服务（可选）</param>
    public RemoteClientManager(
        IToolRegistry toolRegistry,
        ILogger<RemoteClientManager> logger,
        ILoggerFactory? loggerFactory = null,
        McpReconnectAcceptLevel acceptLevel = McpReconnectAcceptLevel.IdentityOnly,
        IEnumerable<IRemoteSyncMiddleware>? syncMiddlewares = null,
        IClockService? clock = null,
        INetworkConnectivityService? networkService = null) {
        ArgumentNullException.ThrowIfNull(toolRegistry);
        ArgumentNullException.ThrowIfNull(logger);

        _toolRegistry = toolRegistry;
        _logger = logger;
        _acceptLevel = acceptLevel;
        _networkService = networkService;

        _clients = new RemoteClientRegistry(clock ?? SystemClockService.Instance);
        _toolSpecCache = new RemoteToolSpecCache();
        _reconnectCts = new RemoteReconnectCtsRegistry();

        if (syncMiddlewares is not null && loggerFactory is not null) {
            _syncPipeline = new PipelineBuilder<RemoteSyncContext>()
                .WithLoggingScope(loggerFactory)
                .UseRange(syncMiddlewares)
                .Build();
        } else if (syncMiddlewares is not null) {
            _syncPipeline = new MiddlewarePipeline<RemoteSyncContext>(syncMiddlewares);
        }
    }

    private void OnClientNotificationReceived(ClientId clientId, McpNotificationReceivedEventArgs args) {
        var method = McpMethodExtensions.FromValue(args.Method);
        switch (method) {
            case McpMethod.NotificationToolsListChanged:
            QueueToolsSync(clientId);
            break;

            case McpMethod.NotificationResourcesListChanged:
            QueueResourcesSync(clientId);
            break;

            case McpMethod.NotificationPromptsListChanged:
            QueuePromptsSync(clientId);
            break;

            case McpMethod.NotificationElicitationComplete:
            NotifyElicitationComplete(clientId, args);
            break;
        }
    }

    private void QueueToolsSync(ClientId clientId) {
        _logger.LogInformation("远程客户端 {ClientId} 发送工具列表变更通知，触发自动同步", clientId);
        _fft.Register(async ct => {
            try {
                var result = await SyncToolsAsync(clientId).ConfigureAwait(false);

                ToolsListChanged?.Invoke(this, new ToolsListChangedEventArgs {
                    ClientId = clientId,
                    SyncResult = result
                });
            } catch (Exception ex) {
                _logger.LogError(ex, "处理远程客户端 {ClientId} 工具变更通知时同步失败", clientId);
            }
        }, $"sync-tools-{clientId}");
    }

    private void QueueResourcesSync(ClientId clientId) {
        _logger.LogInformation("远程客户端 {ClientId} 发送资源列表变更通知，触发自动同步", clientId);
        _fft.Register(async ct => {
            try {
                var result = await SyncResourcesAsync(clientId).ConfigureAwait(false);

                ResourcesListChanged?.Invoke(this, new ResourcesListChangedEventArgs {
                    ClientId = clientId,
                    SyncResult = result
                });
            } catch (Exception ex) {
                _logger.LogError(ex, "处理远程客户端 {ClientId} 资源变更通知时同步失败", clientId);
            }
        }, $"sync-resources-{clientId}");
    }

    private void QueuePromptsSync(ClientId clientId) {
        _logger.LogInformation("远程客户端 {ClientId} 发送提示模板列表变更通知，触发自动同步", clientId);
        _fft.Register(async ct => {
            try {
                var result = await SyncPromptsAsync(clientId).ConfigureAwait(false);

                PromptsListChanged?.Invoke(this, new PromptsListChangedEventArgs {
                    ClientId = clientId,
                    SyncResult = result
                });
            } catch (Exception ex) {
                _logger.LogError(ex, "处理远程客户端 {ClientId} 提示模板变更通知时同步失败", clientId);
            }
        }, $"sync-prompts-{clientId}");
    }

    private void NotifyElicitationComplete(ClientId clientId, McpNotificationReceivedEventArgs args) {
        _logger.LogInformation("远程客户端 {ClientId} 发送引导完成通知", clientId);
        try {
            var elicParams = args.Params.HasValue
                ? args.Params.Value.Deserialize(McpJsonContext.Default.ElicitationCompleteNotificationParams)
                : null;
            var elicitationId = elicParams?.ElicitationId ?? ElicitationId.Empty;
            ElicitationCompleteReceived?.Invoke(this, new ElicitationCompleteEventArgs {
                ClientId = clientId,
                ElicitationId = elicitationId
            });
        } catch (Exception ex) {
            _logger.LogError(ex, "处理远程客户端 {ClientId} 引导完成通知失败", clientId);
        }
    }

    private void OnClientConnectionLost(ClientId clientId, McpConnectionLostEventArgs args) {
        _logger.LogWarning("远程客户端 {ClientId} 连接丢失 (Transport={TransportType})", clientId, args.TransportType);

        if (args.TransportType == "stdio") {
            _logger.LogInformation("Stdio 客户端 {ClientId} 不自动重连，标记为断开", clientId);
            return;
        }

        _fft.Register(async ct => await ReconnectWithBackoffAsync(clientId, args.TransportType).ConfigureAwait(false), $"reconnect-{clientId}");
    }

    /// <summary>
    /// 等待网络恢复 — 网络不可用时阻塞等待(带 30s 超时),恢复后继续重连
    /// </summary>
    private async Task WaitForNetworkAsync(CancellationToken ct) {
        if (_networkService is null) return;
        if (_networkService.IsNetworkAvailable()) return;

        _logger.LogWarning("远程客户端重连:网络不可用,等待恢复...");

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<NetworkConnectivityChangedEventArgs> handler = (_, e) => {
            if (e.CurrentState != NetworkConnectivityState.Offline) tcs.TrySetResult(true);
        };
        using var subscription = _networkService.SubscribeStateChanged(handler);
        try {
            if (!_networkService.IsNetworkAvailable()) {
                await tcs.Task.WaitAsync(FeatureFlagCatalog.GetTimeSpan("RemoteClientManager.WaitTimeoutMs"), ct).ConfigureAwait(false);
            }
        } catch (TimeoutException) {
            _logger.LogWarning("远程客户端重连:等待网络恢复超时(30s),继续重连");
        }

        _logger.LogInformation("远程客户端重连:网络已恢复");
    }

    private async Task ReconnectWithBackoffAsync(ClientId clientId, string transportType) {
        var reconnectCts = _reconnectCts.Setup(clientId);
        NetworkReconnectMetrics.LoopStarted();

        try {
            for (var attempt = 1; attempt <= MaxReconnectAttempts; attempt++) {
                if (reconnectCts.IsCancellationRequested) return;

                NetworkReconnectMetrics.AttemptStarted();
                _logger.LogInformation(
                    "远程客户端 {ClientId} 重连尝试 {Attempt}/{Max} (Transport={TransportType})",
                    clientId, attempt, MaxReconnectAttempts, transportType);

                try {
                    await ReconnectClientAsync(clientId, reconnectCts.Token).ConfigureAwait(false);

                    NetworkReconnectMetrics.Succeeded();
                    _logger.LogInformation("远程客户端 {ClientId} 重连成功", clientId);
                    return;
                } catch (OperationCanceledException) {
                    return;
                } catch (Exception ex) {
                    NetworkReconnectMetrics.AttemptFailed();
                    _logger.LogWarning(ex,
                        "远程客户端 {ClientId} 重连尝试 {Attempt} 失败",
                        clientId, attempt);

                    if (attempt == MaxReconnectAttempts) {
                        NetworkReconnectMetrics.GaveUp();
                        _logger.LogError("远程客户端 {ClientId} 在 {Max} 次重连后仍然失败，放弃重连",
                            clientId, MaxReconnectAttempts);
                        return;
                    }

                    await WaitForNetworkAsync(reconnectCts.Token).ConfigureAwait(false);
                    var backoff = new ExponentialBackoff(
                        TimeSpan.FromMilliseconds(InitialBackoffMs),
                        TimeSpan.FromMilliseconds(MaxBackoffMs));
                    await Task.Delay(backoff.CalculateDelay(attempt - 1), reconnectCts.Token).ConfigureAwait(false);
                }
            }
        } finally {
            NetworkReconnectMetrics.LoopEnded();
            _reconnectCts.Cleanup(clientId, reconnectCts);
        }
    }

    private async Task ReconnectClientAsync(ClientId clientId, CancellationToken cancellationToken) {
        var client = _clients.GetClient(clientId);

        if (client == null) {
            throw new InvalidOperationException($"[MCP024] 客户端 '{clientId}' 未找到");
        }

        try {
            await client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.LogWarning(ex, "RemoteClientManager: Disconnect failed during reconnect for client");
        }

        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

        var syncResult = await SyncToolsAsync(clientId, cancellationToken).ConfigureAwait(false);
        if (!syncResult.Success) {
            _logger.LogWarning("重连后同步工具失败: {Error}", syncResult.ErrorMessage);
        }
    }

    /// <summary>
    /// 注册远程 MCP 客户端（异步）
    /// </summary>
    public Task RegisterClientAsync(ClientId clientId, IMcpClient client, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(clientId.Value);
        ArgumentNullException.ThrowIfNull(client);

        if (!_clients.TryAdd(clientId, client)) {
            throw new InvalidOperationException($"[MCP025] 远程客户端 '{clientId}' 已注册");
        }

        _clientHandlers[clientId] = new ClientEventSubscription(client, clientId, this);

        _logger.LogInformation("已注册远程 MCP 客户端: {ClientId}", clientId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 注销远程 MCP 客户端
    /// </summary>
    public async Task<bool> UnregisterClientAsync(ClientId clientId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(clientId.Value);

        if (await _clients.TryRemoveAsync(clientId).ConfigureAwait(false)) {
            _toolSpecCache.Remove(clientId);
            _reconnectCts.CancelAndRemove(clientId);

            if (_clientHandlers.TryRemove(clientId, out var subscription)) {
                subscription.Dispose();
            }

            _logger.LogInformation("已移除远程 MCP 客户端: {ClientId}", clientId);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 获取远程客户端（异步）
    /// </summary>
    public Task<IMcpClient?> GetClientAsync(ClientId clientId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(clientId.Value);
        return Task.FromResult(_clients.GetClient(clientId));
    }

    /// <summary>
    /// 获取所有远程客户端（异步）
    /// </summary>
    public Task<IReadOnlyDictionary<ClientId, IMcpClient>> GetAllClientsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(_clients.GetAll());

    /// <summary>
    /// 从远程客户端同步工具列表（异步）
    /// </summary>
    /// <param name="clientId">客户端 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具同步结果</returns>
    public async Task<RemoteToolsSyncResult> SyncToolsAsync(
        ClientId clientId,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(clientId.Value);

        if (_syncPipeline is not null) {
            return await SyncToolsViaPipelineAsync(clientId, cancellationToken).ConfigureAwait(false);
        }

        return await SyncToolsDirectAsync(clientId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RemoteToolsSyncResult> SyncToolsViaPipelineAsync(ClientId clientId, CancellationToken cancellationToken) {
        var (client, previousSpecs) = GetClientAndSpecs(clientId);

        var ctx = new RemoteSyncContext {
            ClientId = clientId,
            Operation = RemoteSyncOperation.Tools,
            AcceptLevel = _acceptLevel,
            CancellationToken = cancellationToken,
            Client = client,
            PreviousToolSpecs = previousSpecs ?? [],
        };

        var pipeline = _syncPipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        if (ctx.SyncedNames.Count > 0) {
            var newSpecs = ctx.ToolsResult?.GetData()
                .Select(t => new ToolSpec(
                    McpNameNormalizer.BuildMcpToolName(clientId.Value, t.Name),
                    t.Description,
                    t.InputSchema?.ToString()))
                .ToList();
            if (newSpecs is not null) {
                _toolSpecCache.Update(clientId, newSpecs);
            }
        }

        return new RemoteToolsSyncResult(
            ctx.Success,
            ctx.SyncedNames,
            ctx.ErrorMessage,
            ctx.DriftReport,
            ctx.ReconnectResult);
    }

    private async Task<RemoteToolsSyncResult> SyncToolsDirectAsync(
        ClientId clientId, CancellationToken cancellationToken) {
        var (client, previousSpecs) = GetClientAndSpecs(clientId);

        if (client == null) {
            return new RemoteToolsSyncResult(false, Array.Empty<string>(), $"'{'\''}{clientId}{'\''} 未找到");
        }

        try {
            var toolsResult = await client.ListToolsAsync(cancellationToken).ConfigureAwait(false);

            if (!toolsResult.Success) {
                return new RemoteToolsSyncResult(false, Array.Empty<string>(), toolsResult.ErrorMessage);
            }

            var newSpecs = toolsResult.GetData()
                .Select(t => new ToolSpec(
                    McpNameNormalizer.BuildMcpToolName(clientId.Value, t.Name),
                    t.Description,
                    t.InputSchema?.ToString()))
                .ToList();

            var (driftReport, reconnectResult, rejectedResult) = GuardDrift(clientId, previousSpecs, newSpecs);
            if (rejectedResult is not null) return rejectedResult;

            var toolItems = toolsResult.GetData()
                .Select(tool => {
                    var remoteToolHandler = new RemoteMcpToolDispatch(clientId, client, tool);
                    var fullToolName = McpNameNormalizer.BuildMcpToolName(clientId.Value, tool.Name);
                    return (FullToolName: fullToolName, Handler: remoteToolHandler);
                })
                .ToList();

            await _toolRegistry.RegisterToolsBatchAsync(toolItems.Select(item => item.Handler).ToList(), cancellationToken).ConfigureAwait(false);

            _toolSpecCache.Update(clientId, newSpecs);

            _logger.LogInformation(
                "从远程客户端 {ClientId} 同步了 {Count} 个工具",
                clientId,
                toolItems.Count);

            return new RemoteToolsSyncResult(true, toolItems.Select(t => t.FullToolName).ToList(), DriftReport: driftReport, ReconnectResult: reconnectResult);
        } catch (Exception ex) {
            _logger.LogError(ex, "从远程客户端 {ClientId} 同步工具失败", clientId);
            return new RemoteToolsSyncResult(false, Array.Empty<string>(), ex.Message);
        }
    }

    private (ToolDriftReport? DriftReport, McpReconnectResult? ReconnectResult, RemoteToolsSyncResult? RejectedResult) GuardDrift(
        ClientId clientId, IReadOnlyList<ToolSpec>? previousSpecs, List<ToolSpec> newSpecs) {
        if (previousSpecs is not { Count: > 0 }) return (null, null, null);

        var driftReport = ToolListDriftClassifier.Classify(previousSpecs, newSpecs);
        _logger.LogInformation(
            "远程客户端 {ClientId} 工具漂移检测: {DriftKind} - {Summary}",
            clientId, driftReport.Kind, driftReport.Summary);

        if (!driftReport.IsCacheSafe) {
            _logger.LogWarning(
                "远程客户端 {ClientId} 检测到缓存不安全漂移: {DriftKind}，前缀缓存可能失效",
                clientId, driftReport.Kind);
        }

        var reconnectResult = McpReconnectPolicy.Decide(driftReport, _acceptLevel);
        if (!reconnectResult.Accepted) {
            _logger.LogWarning(
                "远程客户端 {ClientId} 重连策略拒绝同步: {Reason}",
                clientId, reconnectResult.Reason);

            return (driftReport, reconnectResult,
                new RemoteToolsSyncResult(false, Array.Empty<string>(), reconnectResult.Reason, driftReport, reconnectResult));
        }
        return (driftReport, reconnectResult, null);
    }

    /// <summary>获取远程客户端和已知的工具规格</summary>
    private (IMcpClient? Client, IReadOnlyList<ToolSpec>? PreviousSpecs) GetClientAndSpecs(ClientId clientId)
        => (_clients.GetClient(clientId), _toolSpecCache.GetSpecs(clientId));

    /// <summary>
    /// 从远程客户端同步资源（异步）
    /// </summary>
    public async Task<OperationResult<IReadOnlyList<string>>> SyncResourcesAsync(
        ClientId clientId,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(clientId.Value);

        if (_syncPipeline is not null) {
            return await SyncResourcesViaPipelineAsync(clientId, cancellationToken).ConfigureAwait(false);
        }

        return await SyncResourcesDirectAsync(clientId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<IReadOnlyList<string>>> SyncResourcesViaPipelineAsync(ClientId clientId, CancellationToken cancellationToken) {
        var client = _clients.GetClient(clientId);

        var ctx = new RemoteSyncContext {
            ClientId = clientId,
            Operation = RemoteSyncOperation.Resources,
            CancellationToken = cancellationToken,
            Client = client,
        };

        var pipeline = _syncPipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        return ctx.Success
            ? OperationResult<IReadOnlyList<string>>.Ok(ctx.SyncedNames)
            : OperationResult<IReadOnlyList<string>>.Fail(ctx.ErrorMessage ?? "Unknown error");
    }

    private async Task<OperationResult<IReadOnlyList<string>>> SyncResourcesDirectAsync(
        ClientId clientId, CancellationToken cancellationToken) {
        var client = _clients.GetClient(clientId);

        if (client == null) {
            return OperationResult<IReadOnlyList<string>>.Fail($"客户端 '{clientId}' 未找到");
        }

        try {
            var resourcesResult = await client.ListResourcesAsync(cancellationToken).ConfigureAwait(false);

            if (!resourcesResult.Success) {
                return OperationResult<IReadOnlyList<string>>.Fail(resourcesResult.ErrorMessage ?? "Unknown error");
            }

            var resourceUris = resourcesResult.GetData()
                .Select(r => r.Uri)
                .ToList();

            _logger.LogInformation(
                "从远程客户端 {ClientId} 同步了 {Count} 个资源",
                clientId,
                resourceUris.Count);

            return OperationResult<IReadOnlyList<string>>.Ok(resourceUris);
        } catch (Exception ex) {
            _logger.LogError(ex, "从远程客户端 {ClientId} 同步资源失败", clientId);
            return OperationResult<IReadOnlyList<string>>.Fail(ex.Message);
        }
    }

    /// <summary>
    /// 从远程客户端同步提示模板（异步）
    /// </summary>
    public async Task<OperationResult<IReadOnlyList<string>>> SyncPromptsAsync(
        ClientId clientId,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(clientId.Value);

        if (_syncPipeline is not null) {
            return await SyncPromptsViaPipelineAsync(clientId, cancellationToken).ConfigureAwait(false);
        }

        return await SyncPromptsDirectAsync(clientId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<IReadOnlyList<string>>> SyncPromptsViaPipelineAsync(ClientId clientId, CancellationToken cancellationToken) {
        var client = _clients.GetClient(clientId);

        var ctx = new RemoteSyncContext {
            ClientId = clientId,
            Operation = RemoteSyncOperation.Prompts,
            CancellationToken = cancellationToken,
            Client = client,
        };

        var pipeline = _syncPipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        return ctx.Success
            ? OperationResult<IReadOnlyList<string>>.Ok(ctx.SyncedNames)
            : OperationResult<IReadOnlyList<string>>.Fail(ctx.ErrorMessage ?? "Unknown error");
    }

    private async Task<OperationResult<IReadOnlyList<string>>> SyncPromptsDirectAsync(
        ClientId clientId, CancellationToken cancellationToken) {
        var client = _clients.GetClient(clientId);

        if (client == null) {
            return OperationResult<IReadOnlyList<string>>.Fail($"客户端 '{clientId}' 未找到");
        }

        try {
            var promptsResult = await client.ListPromptsAsync(cancellationToken).ConfigureAwait(false);

            if (!promptsResult.Success) {
                return OperationResult<IReadOnlyList<string>>.Fail(promptsResult.ErrorMessage ?? "Unknown error");
            }

            var promptNames = promptsResult.GetData()
                .Select(p => p.Name)
                .ToList();

            _logger.LogInformation(
                "从远程客户端 {ClientId} 同步了 {Count} 个提示模板",
                clientId,
                promptNames.Count);

            return OperationResult<IReadOnlyList<string>>.Ok(promptNames);
        } catch (Exception ex) {
            _logger.LogError(ex, "从远程客户端 {ClientId} 同步提示模板失败", clientId);
            return OperationResult<IReadOnlyList<string>>.Fail(ex.Message);
        }
    }

    /// <summary>
    /// 获取远程客户端数量（异步）
    /// </summary>
    public Task<int> GetClientCountAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(_clients.Count);

    /// <summary>
    /// 清除所有远程客户端
    /// </summary>
    public async Task ClearAllClientsAsync(CancellationToken cancellationToken = default) {
        await _clients.ClearAllAsync().ConfigureAwait(false);
        _toolSpecCache.Clear();
        _logger.LogInformation("所有远程 MCP 客户端已清除");
    }

    /// <summary>
    /// 清除缓存（工具规格缓存等）
    /// </summary>
    public void ClearCache() {
        _toolSpecCache.Clear();
        _logger.LogDebug("RemoteClientManager cache cleared");
    }

    /// <summary>
    /// 异步释放资源 — 释放所有远程客户端及重连令牌
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _reconnectCts.CancelAll();
        _reconnectCts.Clear();

        var allSubscriptions = _clientHandlers.ToArray();
        foreach (var (_, subscription) in allSubscriptions) {
            subscription.Dispose();
        }
        _clientHandlers.Clear();

        await _fft.DisposeAsync(TimeSpan.Zero).ConfigureAwait(false);
        await _clients.ClearAllAsync().ConfigureAwait(false);
        _toolSpecCache.Clear();
    }
}