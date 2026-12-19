namespace IO.ProcessService;

/// <summary>
/// GitHub API 延迟路由 — 按实测延迟排序路由池，优先走最快路由（ADR 0230）
/// <para>探测：进程内首个真实请求前，对所有路由并发发一次 HEAD（只测传输往返，不写健康状态、不算路由失败）</para>
/// <para>等待：预算内等到首个成功样本即按实测延迟重排路由；预算耗尽照常先发业务，探测在后台继续、返回后即时重排</para>
/// <para>缓存：实测延迟写入 gh_cache/route_latency.json，跨进程 TTL 内直接采用，避免每次调用都多付一次 RTT</para>
/// </summary>
public sealed partial class GitHubApiClient {
    private static readonly TimeSpan LatencyProbeBudget = FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.LatencyProbeBudgetMs");
    private static readonly TimeSpan LatencyProbeTimeout = FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.LatencyProbeTimeoutMs");
    private static readonly TimeSpan LatencyCacheTtl = FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.LatencyCacheTtlMs");

    private readonly bool _latencyRoutingEnabled;
    private readonly TaskCompletionSource _latencyReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private LatencyPreference _latencyPreference;
    private Task? _latencyProbeTask;
    private int _latencyStarted;
    private int _latencyBudgetConsumed;
    private int _latencyPersistGate;
    private int _latencyPersistDirty;

    /// <summary>不可变路由偏好快照 — Order 为按实测延迟升序的路由索引（未知延迟排后，同值保持原序）</summary>
    private sealed record LatencyPreference(int[] Order, long[]? LatenciesMs, DateTimeOffset MeasuredAt);

    /// <summary>
    /// 首次真实请求前确保已按延迟排序 — 命中缓存直接采用（零额外 RTT）；否则启动后台并行探测，
    /// 并在预算内等首个成功样本（样本一到即重排，业务立刻发出）
    /// </summary>
    private async Task EnsureLatencyRankingAsync(CancellationToken ct) {
        if (!_latencyRoutingEnabled) return;
        var routes = Volatile.Read(ref _routeState).Routes;
        if (routes.Length <= 1) return;
        if (Interlocked.CompareExchange(ref _latencyStarted, 1, 0) == 0) {
            if (await TryLoadLatencyCacheAsync(routes).ConfigureAwait(false)) return;
            Volatile.Write(ref _latencyProbeTask, RunLatencyProbeAsync(routes));
        }
        if (Volatile.Read(ref _latencyProbeTask) is not { IsCompleted: false }) return;
        if (Interlocked.Exchange(ref _latencyBudgetConsumed, 1) != 0) return;
        await Task.WhenAny(_latencyReady.Task, Task.Delay(LatencyProbeBudget, _timeProvider, ct)).ConfigureAwait(false);
    }

    /// <summary>并行探测各路由 — 每条样本返回即增量重排并落盘（CLI 短命令也能在退出前留下缓存）</summary>
    private async Task RunLatencyProbeAsync(Uri[] routes) {
        var samples = new long[routes.Length];
        Array.Fill(samples, -1);
        try {
            var probes = new Task[routes.Length];
            for (var i = 0; i < routes.Length; i++) probes[i] = ProbeRouteAsync(routes[i], i, samples);
            await Task.WhenAll(probes).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "GitHub API 延迟探测异常，保持当前路由顺序");
        } finally {
            _latencyReady.TrySetResult();
        }
    }

    /// <summary>探测单路由 — HEAD 基地址，任意 HTTP 响应即算样本（只测往返，不校验 API 语义）</summary>
    private async Task ProbeRouteAsync(Uri route, int index, long[] samples) {
        using var timeout = new CancellationTokenSource(LatencyProbeTimeout);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try {
            using var request = new HttpRequestMessage(HttpMethod.Head, route);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            sw.Stop();
            Volatile.Write(ref samples[index], (long)sw.ElapsedMilliseconds);
            ApplyLatencySamples(Volatile.Read(ref _routeState).Routes, samples, _timeProvider.GetUtcNow());
            _latencyReady.TrySetResult();
            ScheduleLatencyCacheSave(Volatile.Read(ref _routeState).Routes, samples);
        } catch (Exception ex) {
            // 探测失败保持 -1（未知延迟），不触碰健康状态机
            _logger?.LogDebug(ex, "GitHub API 延迟探测失败（保持未知延迟）: {Route}", route);
        }
    }

    /// <summary>按样本发布偏好快照 — 顺序发生变化才打日志（JCC_GH_DEBUG=1 可见）</summary>
    private void ApplyLatencySamples(Uri[] routes, long[] samples, DateTimeOffset measuredAt) {
        var current = Volatile.Read(ref _latencyPreference);
        var order = BuildLatencyOrder(samples, routes.Length);
        var latencies = (long[])samples.Clone();
        Volatile.Write(ref _latencyPreference, new LatencyPreference(order, latencies, measuredAt));
        if (order.SequenceEqual(current.Order)) return;
        _logger?.LogWarning("GitHub API 路由按实测延迟排序: {Order}", FormatLatencyOrder(routes, order, latencies));
    }

    /// <summary>排序索引 — 已知延迟升序（OrderBy 稳定，同值保原序），未知延迟排最后</summary>
    private static int[] BuildLatencyOrder(long[] samples, int count) {
        var known = Enumerable.Range(0, count).Where(i => samples[i] >= 0).OrderBy(i => samples[i]);
        var unknown = Enumerable.Range(0, count).Where(i => samples[i] < 0);
        return [.. known, .. unknown];
    }

    private static string FormatLatencyOrder(Uri[] routes, int[] order, long[] latencies) =>
        string.Join(" → ", order.Select(i => latencies[i] >= 0
            ? $"{routes[i].AbsoluteUri} ({latencies[i]}ms)"
            : $"{routes[i].AbsoluteUri} (未知)"));

    /// <summary>延迟缓存文件路径 — 与 gh LSM 缓存同目录，随用户目录隔离</summary>
    private static string LatencyCachePath => Path.Combine(AppDataConstants.Paths.GhCacheDirectory, "route_latency.json");

    /// <summary>读取跨进程延迟缓存 — 路由池与当前完全一致且未超 TTL 才采用</summary>
    private async Task<bool> TryLoadLatencyCacheAsync(Uri[] routes) {
        try {
            var path = LatencyCachePath;
            if (!_fs.FileExists(path)) return false;
            var json = await _fs.ReadAllTextAsync(path).ConfigureAwait(false);
            var dto = JsonSerializer.Deserialize(json, GitHubApiJsonContext.Default.RouteLatencyCacheDto);
            if (dto is null || !CacheMatchesRoutes(dto, routes)) return false;
            var age = _timeProvider.GetUtcNow() - dto.MeasuredAt;
            if (age < TimeSpan.Zero || age > LatencyCacheTtl) return false;
            ApplyLatencySamples(routes, [.. dto.LatenciesMs], dto.MeasuredAt);
            return true;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "GitHub API 延迟缓存读取失败，改为重新探测");
            return false;
        }
    }

    private static bool CacheMatchesRoutes(RouteLatencyCacheDto dto, Uri[] routes) {
        if (dto.Routes.Length != routes.Length || dto.LatenciesMs.Length != routes.Length) return false;
        for (var i = 0; i < routes.Length; i++) {
            if (!string.Equals(dto.Routes[i], routes[i].AbsoluteUri, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>触发异步落盘（去重合并）— 已有写入进行中只置脏标记，由写循环补写最新样本</summary>
    private void ScheduleLatencyCacheSave(Uri[] routes, long[] samples) {
        Interlocked.Exchange(ref _latencyPersistDirty, 1);
        if (Interlocked.CompareExchange(ref _latencyPersistGate, 1, 0) != 0) return;
        _ = LatencyCacheSaveLoopAsync(routes, samples);
    }

    /// <summary>写循环 — 先写一轮再按脏标记决定是否续轮，直至无新样本</summary>
    private async Task LatencyCacheSaveLoopAsync(Uri[] routes, long[] samples) {
        try {
            while (await SaveLatencyCacheOnceAsync(routes, samples).ConfigureAwait(false)) { }
        } catch (Exception ex) {
            Volatile.Write(ref _latencyPersistGate, 0);
            _logger?.LogWarning(ex, "GitHub API 延迟缓存写循环异常退出");
        }
    }

    /// <summary>写一轮并判定是否继续 — 放门后复查脏标记，命中则重新拿门续写，避免放门竞态吞掉最后一个样本</summary>
    private async Task<bool> SaveLatencyCacheOnceAsync(Uri[] routes, long[] samples) {
        Interlocked.Exchange(ref _latencyPersistDirty, 0);
        await TrySaveLatencyCacheAsync(routes, samples).ConfigureAwait(false);
        if (Volatile.Read(ref _latencyPersistDirty) == 1) return true;
        Volatile.Write(ref _latencyPersistGate, 0);
        if (Volatile.Read(ref _latencyPersistDirty) == 0) return false;
        return Interlocked.CompareExchange(ref _latencyPersistGate, 1, 0) == 0;
    }

    /// <summary>写入延迟缓存 — 尽力而为，失败只记日志不影响请求</summary>
    private async Task TrySaveLatencyCacheAsync(Uri[] routes, long[] samples) {
        try {
            var path = LatencyCachePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !_fs.DirectoryExists(dir)) _fs.CreateDirectory(dir);
            var dto = new RouteLatencyCacheDto {
                Routes = [.. routes.Select(r => r.AbsoluteUri)],
                LatenciesMs = [.. samples],
                MeasuredAt = _timeProvider.GetUtcNow(),
            };
            var json = JsonSerializer.Serialize(dto, GitHubApiJsonContext.Default.RouteLatencyCacheDto);
            await _fs.WriteAllTextAsync(path, json).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "GitHub API 延迟缓存写入失败（忽略，不影响本次请求）");
        }
    }
}
