namespace Core.Telemetry;

/// <summary>
/// 心跳看门狗插件 — 主进程侧旁观者协议的「被观察端」（ADR 0269 二期）：
/// <para>① 周期写心跳文件 <c>~/.jcc/runtime/heartbeat/{pid}.json</c>（5s 一次）；</para>
/// <para>② 向感知独立进程投递 <c>heartbeat_stale</c> watch（文件停滞超阈值 = 卡死）；</para>
/// <para>③ 正常卸载时移除 watch 并写终态心跳 — 异常退出/卡死时 watch 残留，由 jccperception 旁观触发上报。</para>
/// <para>开关层级：总开关 JCC_PERCEPTION → 子开关 JCC_PERCEPTION_WATCHDOG（默认开）→ 依赖 JCC_PERCEPTION_DAEMON。</para>
/// </summary>
public sealed partial class HeartbeatWatchdogPlugin : WorkflowPluginBase {
    /// <summary>心跳写入间隔（5s）。</summary>
    private static readonly Duration HeartbeatInterval = Duration.FromMilliseconds(5000);

    /// <summary>watch 注册重试间隔（daemon 未就绪时）。</summary>
    private static readonly Duration RegisterRetryInterval = Duration.FromMilliseconds(30000);

    /// <summary>卸载等待心跳循环退出上限。</summary>
    private static readonly Duration UnloadWait = Duration.FromMilliseconds(2000);

    /// <summary>daemon HTTP 超时。</summary>
    private static readonly Duration HttpTimeout = Duration.FromMilliseconds(5000);

    private IFileSystem? _fileSystem;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private FilePath _heartbeatPath = FilePath.Empty;
    private WatchId? _watchId;
    private WatchdogState _state = WatchdogState.Running;

    /// <summary>看门狗工作状态（写入心跳文件，供排查与终态标记）。</summary>
    private enum WatchdogState { Running, Exiting }

    /// <summary>构造心跳看门狗插件</summary>
    public HeartbeatWatchdogPlugin() : base("Telemetry.HeartbeatWatchdog") { }

    /// <summary>插件名称</summary>
    public override string Name => "Telemetry.HeartbeatWatchdog";

    /// <summary>插件描述</summary>
    public override string Description => "客户端心跳看门狗（jccperception 旁观卡死检测，ADR 0269）";

    /// <summary>加载插件 — 无副作用,仅返回成功</summary>
    public override Task<OperationResult> LoadAsync(PluginContext ctx, CancellationToken cancellationToken = default)
        => Task.FromResult(OperationResult.Ok());

    /// <summary>初始化插件 — 开关判定通过后启动心跳循环与 watch 注册</summary>
    public override Task<OperationResult> InitializeAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.PerceptionWatchdog) || !FeatureFlagCatalog.GetBool(JccFeatureFlag.Perception)) {
            Diag.WriteLine("[HeartbeatWatchdog] 开关关闭，跳过启动");
            return Task.FromResult(OperationResult.Ok());
        }
        if (!JccFeatureFlags.PerceptionDaemonEnabled) {
            Diag.WriteLine("[HeartbeatWatchdog] 感知独立进程开关关闭，旁观者不存在，跳过启动");
            return Task.FromResult(OperationResult.Ok());
        }

        _fileSystem = serviceProvider.GetService<IFileSystem>();
        if (_fileSystem is null) {
            Diag.WriteLine("[HeartbeatWatchdog] IFileSystem 未注册，跳过启动");
            return Task.FromResult(OperationResult.Ok());
        }

        _heartbeatPath = FilePath.From(
            JoinCode.Abstractions.Configuration.AppData.AppDataConstants.Paths.UserRuntimeDirectory
            + Path.DirectorySeparatorChar + "heartbeat" + Path.DirectorySeparatorChar + $"{Environment.ProcessId}.json");
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_cts.Token));
        Diag.WriteLine($"[HeartbeatWatchdog] 启动 pid={Environment.ProcessId} heartbeat={_heartbeatPath}");
        return Task.FromResult(OperationResult.Ok());
    }

    /// <summary>插件特定清理 — 写终态心跳、停心跳循环、移除 watch（全部同步收尾，进程退出前完成）。</summary>
    protected override void OnUnload() {
        _state = WatchdogState.Exiting;
        try { WriteHeartbeatAsync().GetAwaiter().GetResult(); } catch (Exception ex) { Diag.WriteLine($"[HeartbeatWatchdog] 终态心跳写入失败: {ex.GetType().Name}"); }  // style-allow: sync-block — OnUnload 同步收尾边界: 进程退出前须先落终态心跳再释放资源
        try { _cts?.Cancel(); } catch (ObjectDisposedException ex) { Diag.WriteLine($"[HeartbeatWatchdog] cancel 已释放: {ex.Message}"); }
        try { _loop?.Wait(UnloadWait.Value); } catch (AggregateException ex) { Diag.WriteLine($"[HeartbeatWatchdog] 循环收尾异常: {ex.GetBaseException().Message}"); }
        if (_watchId is { } watchId) {
            // 有界同步等待 DELETE 发出 — 若放任 fire-and-forget，进程先退则 watch 残留，
            // daemon 会在 staleMs 后把正常退出误报为卡死；DELETE 丢失时由终态心跳（exiting）兜底。
            try {
                var removed = RemoveWatchSafeAsync(watchId).Wait(UnloadWait.Value);
                if (!removed) Diag.WriteLine("[HeartbeatWatchdog] watch 移除未在时限内完成，由终态心跳兜底");
            } catch (AggregateException ex) {
                Diag.WriteLine($"[HeartbeatWatchdog] watch 移除异常: {ex.GetBaseException().Message}");
            }
        }
        Release();
        _loop = null;
        _fileSystem = null;
    }

    /// <summary>释放 owned 资源 — CTS 成对释放并置空（Entity.Dispose 调用链）。</summary>
    private void Release() {
        _cts?.Dispose();
        _cts = null;
        _watchId = null;
    }

    /// <summary>主循环 — 立即写首拍心跳并尝试注册，随后定时维持。</summary>
    private async Task RunAsync(CancellationToken cancellationToken) {
        var lastRegisterAttempt = DateTime.MinValue;
        try {
            using var timer = new PeriodicTimer(HeartbeatInterval.Value);
            while (true) {
                await WriteHeartbeatAsync().ConfigureAwait(false);
                if (_watchId is null && DateTime.UtcNow - lastRegisterAttempt >= RegisterRetryInterval.Value) {
                    lastRegisterAttempt = DateTime.UtcNow;
                    _watchId = await TryRegisterWatchAsync(cancellationToken).ConfigureAwait(false);
                }
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false)) break;
            }
        } catch (OperationCanceledException) {
            // 正常卸载
        } catch (Exception ex) {
            Diag.WriteLine($"[HeartbeatWatchdog] 循环异常退出: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>写心跳文件（原子性无要求：daemon 只读 LastWriteUtc）。</summary>
    private async Task WriteHeartbeatAsync() {
        if (_fileSystem is null || _heartbeatPath.IsEmpty) return;
        try {
            var dir = Path.GetDirectoryName(_heartbeatPath.Value);
            if (dir is not null && !_fileSystem.DirectoryExists(dir)) _fileSystem.CreateDirectory(dir);
            var json = new StringBuilder(96)
                .Append("{\"pid\":").Append(Environment.ProcessId.ToString(CultureInfo.InvariantCulture))
                .Append(",\"state\":\"").Append(_state == WatchdogState.Exiting ? "exiting" : "running")
                .Append("\",\"updatedAt\":\"").Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
                .Append("\"}");
            await _fileSystem.WriteAllTextAsync(_heartbeatPath.Value, json.ToString(), cancellationToken: CancellationToken.None).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            Diag.WriteLine($"[HeartbeatWatchdog] 心跳写入失败: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>解析 daemon 端点（环境变量覆盖优先，与 PerceptionDaemonLauncher 同规则）。</summary>
    private static string ResolveDaemonBaseUrl() {
        var overrideUrl = Environment.GetEnvironmentVariable(PerceptionDaemonRoutes.EndpointEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideUrl)) return overrideUrl.Trim().TrimEnd('/');
        var appData = JoinCode.Abstractions.Configuration.AppData.AppDataConstants.Paths.JccDirectory;
        var port = PerceptionDaemonRoutes.ComputePort(FeatureFlagCatalog.GetInt("PerceptionDaemon.Port"), appData);
        return PerceptionDaemonRoutes.BuildBaseUrl(port);
    }

    /// <summary>向 daemon 投递 heartbeat_stale watch；失败返回 null 由下轮重试。</summary>
    private async Task<WatchId?> TryRegisterWatchAsync(CancellationToken cancellationToken) {
        if (_heartbeatPath.IsEmpty) return null;
        try {
            var baseUrl = ResolveDaemonBaseUrl();
            var staleMs = FeatureFlagCatalog.GetInt("PerceptionDaemon.WatchdogStaleMs");
            var request = new PerceptionDaemonWatchRequest {
                SessionId = JoinCode.Abstractions.Ids.SessionId.From("*"),
                Kind = PerceptionDaemonWatchKinds.HeartbeatStale,
                Target = _heartbeatPath.Value,
                Value = Math.Max(1000, staleMs).ToString(CultureInfo.InvariantCulture),
                Subject = $"客户端心跳看门狗 pid={Environment.ProcessId}",
                IntervalMs = 15000,
                TtlMs = 86400000,
            };
            using var content = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(request, PerceptionDaemonJsonContext.Default.PerceptionDaemonWatchRequest),
                Encoding.UTF8, "application/json");
            using var response = await s_http.PostAsync($"{baseUrl}{PerceptionDaemonRoutes.Watch}", content, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                Diag.WriteLine($"[HeartbeatWatchdog] watch 注册失败 status={(int)response.StatusCode}");
                return null;
            }
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var result = RelaxedJsonSerializer.Deserialize<PerceptionDaemonWatchResponse>(body, PerceptionDaemonJsonContext.Default);
            if (result?.Watch is not { } watch) return null;
            Diag.WriteLine($"[HeartbeatWatchdog] watch 已注册 id={watch.WatchId} staleMs={request.Value}");
            return watch.WatchId;
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException) {
            Diag.WriteLine($"[HeartbeatWatchdog] watch 注册跳过: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>移除看门狗 watch（正常退出，避免旁观者误报）。</summary>
    private async Task RemoveWatchSafeAsync(WatchId watchId) {
        try {
            var baseUrl = ResolveDaemonBaseUrl();
            using var response = await s_http.DeleteAsync($"{baseUrl}{PerceptionDaemonRoutes.Watch}/{Uri.EscapeDataString(watchId.Value)}", CancellationToken.None).ConfigureAwait(false);
            Diag.WriteLine($"[HeartbeatWatchdog] watch 已移除 id={watchId.Value} status={(int)response.StatusCode}");
        } catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException) {
            Diag.WriteLine($"[HeartbeatWatchdog] watch 移除失败（daemon 可能已退出）: {ex.GetType().Name}");
        }
    }

    private static readonly HttpClient s_http = new() { Timeout = HttpTimeout.Value };
}
