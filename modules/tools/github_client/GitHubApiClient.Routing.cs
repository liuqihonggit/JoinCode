namespace IO.ProcessService;

/// <summary>
/// GitHub API 动态路由 — 路由池 + 健康状态机（ADR 0229）
/// <para>降级信号：传输异常、GitHub 限流/滥用侦测（403/429 + X-RateLimit-Remaining:0 / Retry-After / secondary rate limit 文案）、5xx 重试耗尽</para>
/// <para>失败路由按指数冷却；冷却期内跳过并切下一个可用路由；全部不可用时探测最早恢复者；成功即复位</para>
/// <para>并发模型：路由健康状态为不可变快照 <see cref="RouteState"/>，更新走 CAS（Interlocked.CompareExchange），无显式锁</para>
/// </summary>
public sealed partial class GitHubApiClient {
    private static readonly TimeSpan RouteCooldownBase = FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.RouteCooldownBaseMs");
    private static readonly TimeSpan RouteCooldownMax = FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.RouteCooldownMaxMs");

    private readonly TimeProvider _timeProvider;
    private readonly bool _dynamicRoutingEnabled;
    private RouteState _routeState;
    private int _currentRouteIndex;

    /// <summary>不可变路由健康快照 — 数组发布后不再原地修改，变更走整份拷贝 + CAS</summary>
    private sealed record RouteState(Uri[] Routes, DateTimeOffset[] UnavailableUntil, int[] FailureCounts);

    /// <summary>当前生效路由的基地址（供日志流/下载等非 SendAsync 路径复用）</summary>
    private Uri CurrentBaseUri {
        get {
            var routes = Volatile.Read(ref _routeState).Routes;
            if (routes.Length == 0) return _httpClient.BaseAddress ?? new Uri(DefaultBaseUrl);
            var index = Volatile.Read(ref _currentRouteIndex);
            return routes[index >= 0 && index < routes.Length ? index : 0];
        }
    }

    /// <summary>
    /// 解析备用 URL 列表 — 从 JCC_GITHUB_API_FALLBACK_URLS 环境变量读取(逗号分隔)
    /// </summary>
    private static string[] ParseFallbackUrls() {
        var env = Environment.GetEnvironmentVariable(JccEnvVar.GithubApiFallbackUrls.ToValue());
        if (string.IsNullOrWhiteSpace(env)) return [];
        return env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>构建路由池 — 主路由在首位，备用路由去重后追加；动态路由关闭时仅保留主路由</summary>
    private Uri[] BuildRoutePool(Uri primaryBaseUri) {
        var routes = new List<Uri> { NormalizeBaseUri(primaryBaseUri) };
        if (_dynamicRoutingEnabled) {
            foreach (var raw in ParseFallbackUrls()) {
                if (TryParseFallbackUri(raw, out var uri) && uri is not null
                    && !routes.Any(existing => string.Equals(existing.AbsoluteUri, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))) {
                    routes.Add(uri);
                }
            }
        }
        return [.. routes];
    }

    private bool TryParseFallbackUri(string raw, out Uri? uri) {
        try {
            uri = NormalizeBaseUri(new Uri(EnsureTrailingSlash(raw)));
            return true;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "GitHub API 备用路由解析失败，已忽略: {Url}", raw);
            uri = null;
            return false;
        }
    }

    private static Uri NormalizeBaseUri(Uri uri) {
        var absolute = uri.AbsoluteUri;
        return new Uri(absolute.EndsWith('/') ? absolute : absolute + "/");
    }

    /// <summary>选择本次请求的起始路由 — 按偏好顺序（实测延迟/原始顺序）取第一个健康路由；全部冷却中取最早恢复者探测</summary>
    private int SelectInitialRouteIndex() {
        var snapshot = Volatile.Read(ref _routeState);
        var preference = Volatile.Read(ref _latencyPreference);
        var now = _timeProvider.GetUtcNow();
        foreach (var i in preference.Order) {
            if (snapshot.UnavailableUntil[i] <= now) {
                Volatile.Write(ref _currentRouteIndex, i);
                return i;
            }
        }
        var earliest = preference.Order[0];
        foreach (var i in preference.Order) {
            if (snapshot.UnavailableUntil[i] < snapshot.UnavailableUntil[earliest]) earliest = i;
        }
        Volatile.Write(ref _currentRouteIndex, earliest);
        return earliest;
    }

    /// <summary>从偏好顺序中挑下一个可用备用路由（冷却中/上一条失败路由跳过）</summary>
    private bool TryPickFailoverRoute(int failedIndex, string reason, out int nextIndex) {
        var snapshot = Volatile.Read(ref _routeState);
        var preference = Volatile.Read(ref _latencyPreference);
        var now = _timeProvider.GetUtcNow();
        foreach (var idx in preference.Order) {
            if (idx == failedIndex || snapshot.UnavailableUntil[idx] > now) continue;
            Volatile.Write(ref _currentRouteIndex, idx);
            nextIndex = idx;
            _logger?.LogWarning("GitHub API 路由切换({Reason}): {From} → {To}", reason, snapshot.Routes[failedIndex], snapshot.Routes[idx]);
            return true;
        }
        nextIndex = failedIndex;
        return false;
    }

    /// <summary>记录路由失败 — 失败次数递增并进入冷却；显式冷却用于限流场景（按 Retry-After/RateLimit-Reset）</summary>
    private void RecordRouteFailure(int index, TimeSpan? explicitCooldown = null) {
        while (true) {
            var snapshot = Volatile.Read(ref _routeState);
            var failures = snapshot.FailureCounts[index] + 1;
            var cooldown = explicitCooldown ?? ComputeRouteCooldown(failures);
            if (cooldown < TimeSpan.Zero) cooldown = TimeSpan.Zero;
            if (cooldown > RouteCooldownMax) cooldown = RouteCooldownMax;

            var counts = (int[])snapshot.FailureCounts.Clone();
            counts[index] = failures;
            var until = (DateTimeOffset[])snapshot.UnavailableUntil.Clone();
            until[index] = _timeProvider.GetUtcNow() + cooldown;
            var updated = snapshot with { FailureCounts = counts, UnavailableUntil = until };
            if (Interlocked.CompareExchange(ref _routeState, updated, snapshot) == snapshot) return;
        }
    }

    /// <summary>记录路由成功 — 清零失败计数与冷却</summary>
    private void RecordRouteSuccess(int index) {
        while (true) {
            var snapshot = Volatile.Read(ref _routeState);
            if (snapshot.FailureCounts[index] == 0 && snapshot.UnavailableUntil[index] == default) return;
            var counts = (int[])snapshot.FailureCounts.Clone();
            counts[index] = 0;
            var until = (DateTimeOffset[])snapshot.UnavailableUntil.Clone();
            until[index] = default;
            var updated = snapshot with { FailureCounts = counts, UnavailableUntil = until };
            if (Interlocked.CompareExchange(ref _routeState, updated, snapshot) == snapshot) return;
        }
    }

    private static TimeSpan ComputeRouteCooldown(int failures) {
        var exponent = Math.Min(Math.Max(failures - 1, 0), 10);
        var ms = RouteCooldownBase.TotalMilliseconds * Math.Pow(2, exponent);
        return ms >= RouteCooldownMax.TotalMilliseconds ? RouteCooldownMax : TimeSpan.FromMilliseconds(ms);
    }

    /// <summary>
    /// 判定响应是否属于 GitHub 限流/滥用侦测 — 仅 403/429 且命中 GitHub 限流信号才归类，
    /// 普通 403 权限错误（无信号）不得误判
    /// </summary>
    private bool TryGetRateLimit(HttpResponseMessage response, string responseBody, out TimeSpan? wait) {
        wait = null;
        var code = (int)response.StatusCode;
        if (code is not (403 or 429)) return false;

        var remaining = GetFirstHeaderValue(response, "X-RateLimit-Remaining");
        var retryAfterRaw = GetFirstHeaderValue(response, "Retry-After");
        var hasPrimarySignal = code == 429 || remaining == "0";
        var hasSecondarySignal = retryAfterRaw is not null || LooksLikeSecondaryRateLimit(responseBody);
        if (!hasPrimarySignal && !hasSecondarySignal) return false;

        if (TryParseRetryAfterSeconds(retryAfterRaw, out var retryAfter)) {
            wait = retryAfter;
        } else if (TryParseRateLimitResetWait(response, out var resetWait)) {
            wait = resetWait;
        }
        return true;
    }

    private static string? GetFirstHeaderValue(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static bool TryParseRetryAfterSeconds(string? raw, out TimeSpan wait) {
        wait = default;
        if (string.IsNullOrWhiteSpace(raw) || !int.TryParse(raw.Trim(), out var seconds) || seconds < 0) return false;
        wait = TimeSpan.FromSeconds(seconds);
        return true;
    }

    private bool TryParseRateLimitResetWait(HttpResponseMessage response, out TimeSpan wait) {
        wait = default;
        var raw = GetFirstHeaderValue(response, "X-RateLimit-Reset");
        if (string.IsNullOrWhiteSpace(raw) || !long.TryParse(raw.Trim(), out var epoch)) return false;
        var delta = DateTimeOffset.FromUnixTimeSeconds(epoch) - _timeProvider.GetUtcNow();
        wait = delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        return true;
    }

    private static bool LooksLikeSecondaryRateLimit(string body)
        => !string.IsNullOrEmpty(body)
           && (body.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase)
               || body.Contains("abuse detection", StringComparison.OrdinalIgnoreCase));

    private static string BuildRateLimitError(string responseBody, TimeSpan? wait) {
        if (wait is null) return $"GitHub rate limit exceeded. {responseBody}";
        var seconds = (long)Math.Ceiling(wait.Value.TotalSeconds);
        return $"GitHub rate limit exceeded (reset in {seconds}s). {responseBody}";
    }
}
