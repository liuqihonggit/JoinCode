namespace IO.ProcessService;

/// <summary>
/// GitHub REST API 客户端实现 — HttpClient 直调 https://api.github.com，摆脱系统 gh CLI 依赖
/// <para>ADR: 0073 — 替代 GitHubCommandRunner 起子进程方案</para>
/// <para>Token: JCC_GITHUB_TOKEN → GITHUB_TOKEN → gh CLI 存储位置(Credential Manager/hosts.yml) → 抛 ConfigurationException</para>
/// <para>Base URL: JCC_GITHUB_API_URL 默认 https://api.github.com（支持 Enterprise）</para>
/// <para>Rate limit: 403 + X-RateLimit-Remaining:0 → Retry-After → 重试（最多 3 次）</para>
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
    public GitHubApiClient(
        HttpClient httpClient,
        IFileSystem fs,
        ILogger<GitHubApiClient>? logger = null,
        Func<string?>? ghTokenResolver = null,
        IDownloader? downloader = null) {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _ghTokenResolver = ghTokenResolver;
        _downloader = downloader;
        _logger = logger;

        if (_httpClient.BaseAddress is null) {
            var baseUrl = Environment.GetEnvironmentVariable(JccEnvVar.GithubApiUrl.ToValue());
            _httpClient.BaseAddress = new Uri(string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : EnsureTrailingSlash(baseUrl));
        }

        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0) {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }

        if (!_httpClient.DefaultRequestHeaders.Accept.Any(a => a.MediaType == AcceptHeader)) {
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(AcceptHeader));
        }
    }

    private async Task<GitHubApiResponse?> HandleSendExceptionAsync(
        Exception ex, HttpMethod method, string path, bool routeSwitched, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        _logger?.LogError(ex, "GitHub API 请求失败: {Method} {Path}", method, path);
        if (!routeSwitched && await TrySwitchToFallbackRouteAsync(ct).ConfigureAwait(false)) {
            return null;
        }
        var friendlyError = await BuildNetworkErrorMessageAsync(ex, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new GitHubApiResponse { Success = false, StatusCode = 0, Error = friendlyError };
    }

    private async Task<GitHubApiResponse?> HandleRateLimitedAsync(
        HttpResponseMessage response, string responseBody, CancellationToken ct) {
        var retryAfter = ParseRetryAfter(response);
        if (retryAfter is null || retryAfter.Value > FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.RetryAfterThresholdMs")) {
            return new GitHubApiResponse { Success = false, StatusCode = 429, Error = $"GitHub rate limit exceeded. {responseBody}" };
        }
        _logger?.LogWarning("GitHub rate limit 命中，{Delay}s 后重试", retryAfter.Value.TotalSeconds);
        await Task.Delay(retryAfter.Value, ct).ConfigureAwait(false);
        return null;
    }

    private (GitHubApiResponse? Failure, TimeSpan RetryDelay) HandleNonSuccessStatus(
        string responseBody, int statusCode, int retry5xx, HttpMethod method, string path) {
        if (Is5xxRetryable(statusCode) && retry5xx < Max5xxRetries) {
            var backoff = Compute5xxBackoff(retry5xx + 1);
            _logger?.LogWarning("GitHub API 5xx({Code}), 第{Retry}次重试,{Backoff:F0}s 后重试: {Method} {Path}",
                statusCode, retry5xx + 1, backoff.TotalSeconds, method, path);
            return (null, backoff);
        }
        var errorMsg = ExtractErrorMessage(responseBody) ?? $"HTTP {statusCode}";
        return (new GitHubApiResponse { Success = false, StatusCode = statusCode, Error = errorMsg, Body = responseBody }, default);
    }

    /// <summary>
    /// 通用 REST API 调用 — 构造请求 → 发送 → 处理 rate limit → 解析响应 → 分页合并
    /// </summary>
    public async Task<GitHubApiResponse> SendAsync(
        HttpMethod method,
        string path,
        string? body = null,
        IReadOnlyDictionary<string, string>? query = null,
        bool paginate = false,
        CancellationToken ct = default) {
        var token = ResolveToken();
        var effectivePath = NormalizePath(path);
        var allBodies = new List<string>();
        string? nextUrl = null;
        var lastStatusCode = 0;
        var isFirstPage = true;
        var routeSwitched = false;
        var retry5xx = 0;

        while (true) {
            using var request = BuildRequest(method, isFirstPage ? effectivePath : (nextUrl ?? effectivePath), body, query, token, isFirstPage);
            HttpResponseMessage response;
            try {
                response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                var failure = await HandleSendExceptionAsync(ex, method, path, routeSwitched, ct).ConfigureAwait(false);
                if (failure is not null) return failure;
                routeSwitched = true;
                isFirstPage = true;
                nextUrl = null;
                allBodies.Clear();
                continue;
            }

            using (response) {
                lastStatusCode = (int)response.StatusCode;
                var (responseBody, readFailure) = await ReadBodyOrFailureAsync(response, ct).ConfigureAwait(false);
                if (readFailure is not null) return readFailure;

                if (IsRateLimited(response)) {
                    var rateLimitFailure = await HandleRateLimitedAsync(response, responseBody, ct).ConfigureAwait(false);
                    if (rateLimitFailure is not null) return rateLimitFailure;
                    continue;
                }

                if (!response.IsSuccessStatusCode) {
                    var (failure, retryDelay) = HandleNonSuccessStatus(responseBody, lastStatusCode, retry5xx, method, path);
                    if (failure is not null) return failure;
                    retry5xx++;
                    await Task.Delay(retryDelay, ct).ConfigureAwait(false);
                    continue;
                }

                allBodies.Add(responseBody);
                retry5xx = 0;
                nextUrl = ParseLinkHeaderNext(response.Headers);

                if (!paginate || string.IsNullOrEmpty(nextUrl)) {
                    break;
                }
            }

            isFirstPage = false;
            body = null;
            query = null;
        }

        var merged = paginate && allBodies.Count > 1 ? MergeJsonArrays(allBodies) : allBodies[0];
        return new GitHubApiResponse { Success = true, StatusCode = lastStatusCode, Body = merged, NextPageUrl = nextUrl };
    }

}
