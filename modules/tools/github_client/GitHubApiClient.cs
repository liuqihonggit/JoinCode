namespace IO.ProcessService;

/// <summary>
/// GitHub REST API 客户端实现 — HttpClient 直调 https://api.github.com，摆脱系统 gh CLI 依赖
/// <para>ADR: 0073 — 替代 GitHubCommandRunner 起子进程方案；ADR 0229 — 动态路由（路由池/冷却/限流切换）</para>
/// <para>Token: JCC_GITHUB_TOKEN → GITHUB_TOKEN → gh CLI 存储位置(Credential Manager/hosts.yml) → 抛 ConfigurationException</para>
/// <para>Base URL: JCC_GITHUB_API_URL 默认 https://api.github.com（支持 Enterprise）；备用路由 JCC_GITHUB_API_FALLBACK_URLS</para>
/// <para>Rate limit: 403/429 + 限流信号 → 解析 Retry-After/X-RateLimit-Reset → 有备用路由先切换，否则短等待重试（最多 MaxRateLimitRetries 次）</para>
/// <para>SendAsync 取消: 调用方取消继续抛出；HttpClient 自身超时映射为 StatusCode=0 的网络失败</para>
/// <para>分页: Link header rel=next，paginate=true 时自动跟随合并 JSON 数组</para>
/// </summary>
public sealed partial class GitHubApiClient : ServiceEntity, IGitHubApiClient {
    private readonly HttpClient _httpClient;
    private readonly IFileSystem _fs;
    private readonly Func<string?>? _ghTokenResolver;
    private readonly IDownloader? _downloader;
    private readonly ILogger<GitHubApiClient>? _logger;

    private const string DefaultBaseUrl = JccEndpoints.GitHubApiBase + "/";
    private const string AcceptHeader = "application/vnd.github+json";
    private const string UserAgent = "jcc/1.0";
    private static readonly int MaxRateLimitRetries = FeatureFlagCatalog.GetInt("GitHubApiClient.MaxRateLimitRetries"); // yaml默认 3
    private static readonly int Max5xxRetries = FeatureFlagCatalog.GetInt("GitHubApiClient.Max5xxRetries"); // yaml默认 3
    private static readonly TimeSpan RetryAfterThreshold = FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.RetryAfterThresholdMs"); // yaml默认 1 分钟

    private static bool Is5xxRetryable(int statusCode) => statusCode is >= 500 and < 600;

    private static TimeSpan Compute5xxBackoff(int retry) => TimeSpan.FromSeconds(Math.Pow(2, retry));

    /// <summary>
    /// 构造 GitHub REST API 客户端
    /// </summary>
    /// <param name="httpClient">HTTP 客户端实例</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="ghTokenResolver">可选自定义 token 解析器</param>
    /// <param name="downloader">多线程分片下载器(artifact 下载用,可选,未注入时回退单线程流式)</param>
    /// <param name="timeProvider">可选时间源（测试注入冷却/限流时间）</param>
    public GitHubApiClient(
        HttpClient httpClient,
        IFileSystem fs,
        ILogger<GitHubApiClient>? logger = null,
        Func<string?>? ghTokenResolver = null,
        IDownloader? downloader = null,
        TimeProvider? timeProvider = null) {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _ghTokenResolver = ghTokenResolver;
        _downloader = downloader;
        _logger = logger;

        if (_httpClient.BaseAddress is null) {
            var baseUrl = Environment.GetEnvironmentVariable(JccEnvVar.GithubApiUrl.ToValue());
            _httpClient.BaseAddress = new Uri(string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : EnsureTrailingSlash(baseUrl));
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
        _dynamicRoutingEnabled = JccFeatureFlags.GitHubApiDynamicRoutingEnabled;
        var routes = BuildRoutePool(_httpClient.BaseAddress);
        _routeState = new RouteState(routes, new DateTimeOffset[routes.Length], new int[routes.Length]);
        _currentRouteIndex = 0;
        _latencyRoutingEnabled = JccFeatureFlags.GitHubApiLatencyRoutingEnabled;
        _latencyPreference = new LatencyPreference([.. Enumerable.Range(0, routes.Length)], null, default);

        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0) {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }

        if (!_httpClient.DefaultRequestHeaders.Accept.Any(a => a.MediaType == AcceptHeader)) {
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(AcceptHeader));
        }
    }

    /// <summary>
    /// 通用 REST API 调用 — 构造请求 → 发送 → 处理动态路由/限流 → 解析响应 → 分页合并
    /// </summary>
    public async Task<GitHubApiResponse> SendAsync(
        HttpMethod method,
        string path,
        string? body = null,
        IReadOnlyDictionary<string, string>? query = null,
        bool paginate = false,
        CancellationToken ct = default) {
        var ctx = new SendContext(method, path, NormalizePath(path), ResolveToken(), body, query, paginate) {
            FailoverBudget = _dynamicRoutingEnabled ? Math.Max(0, Volatile.Read(ref _routeState).Routes.Length - 1) : 0,
        };
        await EnsureLatencyRankingAsync(ct).ConfigureAwait(false);
        ctx.RouteIndex = SelectInitialRouteIndex();
        while (true) {
            var result = await SendAttemptAsync(ctx, ct).ConfigureAwait(false);
            if (result is not null) return result;
        }
    }

    /// <summary>单次尝试 — 返回 null 表示内部已安排重试/切换路由</summary>
    private async Task<GitHubApiResponse?> SendAttemptAsync(SendContext ctx, CancellationToken ct) {
        var baseUri = Volatile.Read(ref _routeState).Routes[ctx.RouteIndex];
        var targetPath = ctx.IsFirstPage || string.IsNullOrEmpty(ctx.NextUrl) ? ctx.EffectivePath : ctx.NextUrl;
        using var request = BuildRequest(
            ctx.Method,
            targetPath,
            ctx.IsFirstPage ? ctx.Body : null,
            ctx.IsFirstPage ? ctx.Query : null,
            ctx.Token,
            baseUri);
        HttpResponseMessage response;
        try {
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            return await HandleTransportExceptionAsync(ctx, ex, ct).ConfigureAwait(false);
        }
        using (response) {
            return await HandleResponseAsync(ctx, response, ct).ConfigureAwait(false);
        }
    }

    private async Task<GitHubApiResponse?> HandleTransportExceptionAsync(SendContext ctx, Exception ex, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        _logger?.LogError(ex, "GitHub API 请求失败: {Method} {Path}", ctx.Method, ctx.Path);
        RecordRouteFailure(ctx.RouteIndex);
        if (TryFailover(ctx, "transport")) return null;
        var friendlyError = await BuildNetworkErrorMessageAsync(ex, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new GitHubApiResponse { Success = false, StatusCode = 0, Error = friendlyError };
    }

    private async Task<GitHubApiResponse?> HandleResponseAsync(SendContext ctx, HttpResponseMessage response, CancellationToken ct) {
        ctx.LastStatusCode = (int)response.StatusCode;
        var (responseBody, readFailure) = await ReadBodyOrFailureAsync(response, ct).ConfigureAwait(false);
        if (readFailure is not null) {
            RecordRouteFailure(ctx.RouteIndex);
            return TryFailover(ctx, "body-read") ? null : readFailure;
        }
        if (TryGetRateLimit(response, responseBody, out var rateLimitWait)) {
            return await HandleRateLimitedAsync(ctx, responseBody, rateLimitWait, ct).ConfigureAwait(false);
        }
        if (!response.IsSuccessStatusCode) {
            return await HandleErrorStatusAsync(ctx, responseBody, ct).ConfigureAwait(false);
        }
        return CompletePage(ctx, response, responseBody);
    }

    private async Task<GitHubApiResponse?> HandleRateLimitedAsync(
        SendContext ctx, string responseBody, TimeSpan? wait, CancellationToken ct) {
        RecordRouteFailure(ctx.RouteIndex, wait);
        if (TryFailover(ctx, "rate-limit")) return null;
        if (wait is not null && wait.Value <= RetryAfterThreshold && ctx.RateLimitRetries < MaxRateLimitRetries) {
            ctx.RateLimitRetries++;
            _logger?.LogWarning("GitHub rate limit 命中，{Delay}s 后重试(第{Retry}次)", wait.Value.TotalSeconds, ctx.RateLimitRetries);
            if (wait.Value > TimeSpan.Zero) {
                await Task.Delay(wait.Value, ct).ConfigureAwait(false);
            }
            return null;
        }
        return new GitHubApiResponse { Success = false, StatusCode = 429, Error = BuildRateLimitError(responseBody, wait) };
    }

    private async Task<GitHubApiResponse?> HandleErrorStatusAsync(SendContext ctx, string responseBody, CancellationToken ct) {
        if (Is5xxRetryable(ctx.LastStatusCode)) {
            return await Handle5xxAsync(ctx, responseBody, ct).ConfigureAwait(false);
        }
        return BuildErrorResponse(ctx.LastStatusCode, responseBody);
    }

    private async Task<GitHubApiResponse?> Handle5xxAsync(SendContext ctx, string responseBody, CancellationToken ct) {
        if (ctx.Retry5xx < Max5xxRetries) {
            var backoff = Compute5xxBackoff(ctx.Retry5xx + 1);
            _logger?.LogWarning("GitHub API 5xx({Code}), 第{Retry}次重试,{Backoff:F0}s 后重试: {Method} {Path}",
                ctx.LastStatusCode, ctx.Retry5xx + 1, backoff.TotalSeconds, ctx.Method, ctx.Path);
            ctx.Retry5xx++;
            await Task.Delay(backoff, ct).ConfigureAwait(false);
            return null;
        }
        RecordRouteFailure(ctx.RouteIndex);
        if (TryFailover(ctx, "5xx")) return null;
        return BuildErrorResponse(ctx.LastStatusCode, responseBody);
    }

    private GitHubApiResponse BuildErrorResponse(int statusCode, string responseBody) {
        var errorMsg = ExtractErrorMessage(responseBody) ?? $"HTTP {statusCode}";
        return new GitHubApiResponse { Success = false, StatusCode = statusCode, Error = errorMsg, Body = responseBody };
    }

    /// <summary>一页成功响应收尾 — 重置健康计数，分页未完则返回 null 继续下一页，否则返回最终结果</summary>
    private GitHubApiResponse? CompletePage(SendContext ctx, HttpResponseMessage response, string responseBody) {
        RecordRouteSuccess(ctx.RouteIndex);
        ctx.Bodies.Add(responseBody);
        ctx.Retry5xx = 0;
        ctx.NextUrl = ParseLinkHeaderNext(response.Headers);
        if (ctx.Paginate && !string.IsNullOrEmpty(ctx.NextUrl)) {
            ctx.IsFirstPage = false;
            return null;
        }
        var merged = ctx.Paginate && ctx.Bodies.Count > 1 ? MergeJsonArrays(ctx.Bodies) : ctx.Bodies[0];
        return new GitHubApiResponse { Success = true, StatusCode = ctx.LastStatusCode, Body = merged, NextPageUrl = ctx.NextUrl };
    }

    /// <summary>进入备用路由 — 扣减切换预算、重置分页进度；无预算或无可用备用路由返回 false</summary>
    private bool TryFailover(SendContext ctx, string reason) {
        if (ctx.FailoverBudget <= 0) return false;
        if (!TryPickFailoverRoute(ctx.RouteIndex, reason, out var next)) return false;
        ctx.FailoverBudget--;
        ctx.RouteIndex = next;
        ctx.RestartFromFirstPage();
        return true;
    }

    /// <summary>单次 SendAsync 的可变上下文（分页进度/重试计数/路由游标）</summary>
    private sealed class SendContext(
        HttpMethod method,
        string path,
        string effectivePath,
        string token,
        string? body,
        IReadOnlyDictionary<string, string>? query,
        bool paginate) {
        /// <summary>HTTP 方法</summary>
        public HttpMethod Method { get; } = method;
        /// <summary>调用方原始路径（日志用）</summary>
        public string Path { get; } = path;
        /// <summary>归一化后的 API 路径</summary>
        public string EffectivePath { get; } = effectivePath;
        /// <summary>鉴权 token</summary>
        public string Token { get; } = token;
        /// <summary>请求体（仅首页携带）</summary>
        public string? Body { get; } = body;
        /// <summary>查询参数（仅首页携带，空用空字典避免 null）</summary>
        public IReadOnlyDictionary<string, string> Query { get; } = query ?? new Dictionary<string, string>();
        /// <summary>是否自动分页</summary>
        public bool Paginate { get; } = paginate;
        /// <summary>已收集的响应页</summary>
        public List<string> Bodies { get; } = [];
        /// <summary>Link header 的下一页地址</summary>
        public string? NextUrl { get; set; }
        /// <summary>最近一次 HTTP 状态码</summary>
        public int LastStatusCode { get; set; }
        /// <summary>是否首页（分页后续页为 false）</summary>
        public bool IsFirstPage { get; set; } = true;
        /// <summary>5xx 重试计数</summary>
        public int Retry5xx { get; set; }
        /// <summary>限流重试计数</summary>
        public int RateLimitRetries { get; set; }
        /// <summary>剩余路由切换次数</summary>
        public int FailoverBudget { get; set; }
        /// <summary>当前路由索引</summary>
        public int RouteIndex { get; set; }

        /// <summary>切换路由/重试后从头取：重置分页与重试计数</summary>
        public void RestartFromFirstPage() {
            IsFirstPage = true;
            NextUrl = null;
            Bodies.Clear();
            Retry5xx = 0;
            RateLimitRetries = 0;
        }
    }
}
