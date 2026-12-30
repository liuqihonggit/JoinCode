namespace Core.Scheduling.Tasks;

/// <summary>
/// MCP 监控任务执行器 — 轮询 MCP 服务器的 tools/resources 变更,通过状态机管理会话生命周期(Starting→Running→Stopped/Error),
/// 支持自动重连、事件过滤与遥测上报。
/// </summary>
public sealed partial class MonitorMcpTaskExecutor : IMonitorMcpTaskExecutor, IAsyncDisposable {
    private readonly IMcpToolRegistry _mcpToolRegistry;
    private readonly ILogger<MonitorMcpTaskExecutor>? _logger;
    private readonly ITelemetryService? _telemetryService;
    private readonly IClockService _clock;
    private readonly ConcurrentDictionary<MonitorId, MonitorSession> _sessions = new();
    private int _monitorIdCounter;
    private int _disposed;

    /// <summary>
    /// 监控事件 — 当 MCP 服务器发生 tools_update/resources_update 等事件时触发。
    /// </summary>
    public event EventHandler<McpMonitorEventArgs>? MonitorEvent;

    /// <summary>
    /// 构造 MCP 监控任务执行器。
    /// </summary>
    /// <param name="mcpToolRegistry">MCP 工具注册表,用于解析远程 MCP 客户端。</param>
    /// <param name="logger">日志记录器,可选。</param>
    /// <param name="telemetryService">遥测服务,可选,用于记录监控操作指标。</param>
    /// <param name="clock">时钟服务,可选,默认使用系统时钟。</param>
    public MonitorMcpTaskExecutor(IMcpToolRegistry mcpToolRegistry, ILogger<MonitorMcpTaskExecutor>? logger = null, ITelemetryService? telemetryService = null, IClockService? clock = null) {
        _mcpToolRegistry = mcpToolRegistry;
        _logger = logger;
        _telemetryService = telemetryService;
        _clock = clock ?? SystemClockService.Instance;
    }

    /// <inheritdoc/>
    public async Task<MonitorId> StartMonitoringAsync(McpMonitorConfig config, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(config);

        var monitorId = MonitorId.From($"monitor-{Interlocked.Increment(ref _monitorIdCounter):D4}");
        var session = new MonitorSession(monitorId, config);

        _sessions[monitorId] = session;


        _ = FireAndForgetTask<Unit>.Run(async ct => await RunMonitorLoopAsync(session, ct).ConfigureAwait(false), $"mcp-monitor-{monitorId.Value}");

        RecordMonitorMetrics("start", config.ServerName, true);
        return monitorId;
    }

    /// <inheritdoc/>
    public async Task StopMonitoringAsync(MonitorId monitorId, CancellationToken ct = default) {

        if (_sessions.TryRemove(monitorId, out var session)) {
            await session.DisposeAsync().ConfigureAwait(false);
            RecordMonitorMetrics("stop", session.Config.ServerName, true);
        }

    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<McpMonitorStatus>> GetActiveMonitorsAsync(CancellationToken ct = default) {

        return _sessions.Values.Select(s => s.ToStatus()).ToList();

    }

    /// <summary>
    /// 异步释放所有监控会话与锁资源。
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        await CleanupSessionsAsync().ConfigureAwait(false);
    }

    /// <summary>清理所有监控会话</summary>
    private async Task CleanupSessionsAsync() {
        foreach (var session in _sessions.Values) {
            await session.DisposeAsync().ConfigureAwait(false);
        }

        _sessions.Clear();
    }

    private async Task RunMonitorLoopAsync(MonitorSession session, CancellationToken externalCt) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt, session.Cts.Token);

        try {
            var client = await ResolveMcpClientAsync(session.Config.ServerName).ConfigureAwait(false);

            if (client is null) {
                session.Trigger(MonitorSessionEvent.Fail);
                _logger?.LogError("Failed to resolve MCP client for server {ServerName}", session.Config.ServerName);
                return;
            }

            session.Trigger(MonitorSessionEvent.Started);

            while (!linkedCts.Token.IsCancellationRequested) {
                try {
                    await PollMcpServerAsync(session, client, linkedCts.Token).ConfigureAwait(false);
                    await Task.Delay(session.Config.PollInterval, linkedCts.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) {
                    break;
                } catch (Exception ex) when (session.Config.AutoReconnect) {
                    session.Trigger(MonitorSessionEvent.Fail);
                    _logger?.LogWarning(ex, "Monitor {MonitorId} encountered error, attempting reconnect", session.MonitorId);

                    var reconnected = await TryReconnectAsync(session, linkedCts.Token).ConfigureAwait(false);
                    if (!reconnected) break;

                    session.Trigger(MonitorSessionEvent.Recover);
                } catch (Exception ex) {
                    session.Trigger(MonitorSessionEvent.Fail);
                    _logger?.LogError(ex, "Monitor {MonitorId} failed", session.MonitorId);
                    break;
                }
            }
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            session.Trigger(MonitorSessionEvent.Fail);
            _logger?.LogError(ex, "Monitor {MonitorId} loop crashed", session.MonitorId);
        } finally {
            if (session.State != MonitorState.Error) {
                session.Trigger(MonitorSessionEvent.Stop);
            }
        }
    }

    private async Task<IMcpClient?> ResolveMcpClientAsync(string serverName) {
        try {
            var clients = await _mcpToolRegistry.GetAllRemoteClientsAsync().ConfigureAwait(false);
            return clients.TryGetValue(ClientId.From(serverName), out var client) ? client : null;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "Failed to resolve MCP client for {ServerName}", serverName);
            return null;
        }
    }

    private async Task PollMcpServerAsync(MonitorSession session, IMcpClient client, CancellationToken ct) {
        if (!client.IsConnected) {
            if (session.Config.AutoReconnect) {
                await client.ConnectAsync(ct).ConfigureAwait(false);
            } else {
                return;
            }
        }

        var toolsResult = await client.ListToolsAsync(ct).ConfigureAwait(false);

        if (toolsResult.Success && toolsResult.GetData().Count > 0) {
            OnMonitorEvent(session, "tools_update", new Dictionary<string, JsonElement> {
                ["toolCount"] = JsonElementHelper.FromInt32(toolsResult.GetData().Count),
                ["tools"] = JsonElementHelper.FromObject(toolsResult.GetData().Select(t => t.Name).ToList(), SchedulingJsonContext.Default.ListString)
            });
        }

        var resourcesResult = await client.ListResourcesAsync(ct).ConfigureAwait(false);

        if (resourcesResult.Success && resourcesResult.GetData().Count > 0) {
            OnMonitorEvent(session, "resources_update", new Dictionary<string, JsonElement> {
                ["resourceCount"] = JsonElementHelper.FromInt32(resourcesResult.GetData().Count)
            });
        }
    }

    private async Task<bool> TryReconnectAsync(MonitorSession session, CancellationToken ct) {
        for (var i = 0; i < 3; i++) {
            try {
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, i)), ct).ConfigureAwait(false);
                var client = await ResolveMcpClientAsync(session.Config.ServerName).ConfigureAwait(false);
                if (client is not null) {
                    await client.ConnectAsync(ct).ConfigureAwait(false);
                    return true;
                }
            } catch (OperationCanceledException) {
                return false;
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "MCP 客户端连接失败: {Server}", session.Config.ServerName);
            }
        }

        return false;
    }

    private void OnMonitorEvent(MonitorSession session, string eventType, Dictionary<string, JsonElement> data) {
        if (session.Config.EventFilterSet.Count > 0 && !session.Config.EventFilterSet.Contains(eventType)) {
            return;
        }

        if (session.EventsReceived >= session.Config.MaxEvents) {
            return;
        }

        Interlocked.Increment(ref session.EventsReceivedField);
        session.LastEventAt = _clock.GetUtcNow();

        var args = new McpMonitorEventArgs {
            MonitorId = session.MonitorId,
            ServerName = session.Config.ServerName,
            EventType = eventType,
            Data = data
        };

        MonitorEvent?.Invoke(this, args);
    }

    private void RecordMonitorMetrics(string operation, string serverName, bool isSuccess)
        => _telemetryService?.RecordCount("scheduling.monitor.count", new Dictionary<string, string> { ["operation"] = operation, ["server"] = serverName, ["success"] = isSuccess.ToString() }, "count", "MCP monitor operation count");
}
