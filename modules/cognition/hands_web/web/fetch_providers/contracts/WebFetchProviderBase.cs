namespace Services.Web;

/// <summary>
/// 网页获取供应商抽象基类 — 统一模板流程：可用性检查、URL 校验、单次请求超时、失败分类与重试退避、异常包装。
/// 子类只实现 <see cref="FetchCoreAsync"/> 的供应商协议（端点、鉴权、请求/响应 DTO），并按需覆写 URL 限制、失败文案与重试判定。
/// </summary>
public abstract class WebFetchProviderBase : IWebFetchProvider, IAsyncDisposable {
    private static readonly int DefaultMaxAttempts = FeatureFlagCatalog.GetInt("WebFetchProvider.MaxAttempts");
    private static readonly TimeSpan DefaultRequestTimeout = FeatureFlagCatalog.GetTimeSpan("WebFetchProvider.RequestTimeoutMs");
    private static readonly TimeSpan DefaultRetryBaseDelay = FeatureFlagCatalog.GetTimeSpan("WebFetchProvider.RetryBaseDelayMs");
    private static readonly TimeSpan DefaultRetryMaxDelay = FeatureFlagCatalog.GetTimeSpan("WebFetchProvider.RetryMaxDelayMs");

    private readonly ILogger? _logger;

    /// <summary>
    /// 初始化 <see cref="WebFetchProviderBase"/> 实例。
    /// </summary>
    /// <param name="logger">可选日志记录器，子类传入用于错误日志。</param>
    protected WebFetchProviderBase(ILogger? logger = null) {
        _logger = logger;
    }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public virtual int Priority => 100;

    /// <inheritdoc />
    public virtual bool IsAvailable => true;

    /// <summary>
    /// 供应商不可用时的原因（用于向调用方暴露缺少的配置）。
    /// </summary>
    protected virtual string? UnavailableReason => null;

    /// <summary>
    /// 允许的最大 URL 字符数，默认不限制；供应商有上限时覆写。
    /// </summary>
    protected virtual int MaxUrlLength => int.MaxValue;

    /// <summary>
    /// 最大尝试次数（含首次），默认读取参数 <c>WebFetchProvider.MaxAttempts</c>。
    /// </summary>
    protected virtual int MaxAttempts => DefaultMaxAttempts;

    /// <summary>
    /// 单次请求超时，默认读取参数 <c>WebFetchProvider.RequestTimeoutMs</c>。
    /// </summary>
    protected virtual TimeSpan RequestTimeout => DefaultRequestTimeout;

    /// <summary>
    /// 重试基础退避时长，默认读取参数 <c>WebFetchProvider.RetryBaseDelayMs</c>。
    /// </summary>
    protected virtual TimeSpan RetryBaseDelay => DefaultRetryBaseDelay;

    /// <summary>
    /// 重试最大退避时长，默认读取参数 <c>WebFetchProvider.RetryMaxDelayMs</c>。
    /// </summary>
    protected virtual TimeSpan RetryMaxDelay => DefaultRetryMaxDelay;

    /// <summary>
    /// 子类可用的日志记录器。
    /// </summary>
    protected ILogger? Logger => _logger;

    /// <inheritdoc />
    public async Task<WebFetchResult> FetchAsync(string url, CancellationToken cancellationToken = default) {
        if (!IsAvailable) {
            var reason = UnavailableReason ?? $"{Name} provider is not configured";
            _logger?.LogWarning("{ProviderName} Fetch 不可用: {Reason}", Name, reason);
            return CreateFailure(url, WebFetchFailureKind.Unavailable, reason);
        }

        var validationFailure = ValidateUrl(url);
        if (validationFailure is not null) {
            return validationFailure;
        }

        WebFetchResult? lastResult = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++) {
            using var timeoutCts = TimeoutHelper.CreateLinkedTimeout(cancellationToken, RequestTimeout);
            try {
                var result = await FetchCoreAsync(url, timeoutCts.Token).ConfigureAwait(false);
                lastResult = result with { ProviderName = result.ProviderName ?? Name };
                if (lastResult.Success) {
                    return lastResult;
                }
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (OperationCanceledException) {
                lastResult = CreateFailure(url, WebFetchFailureKind.Timeout,
                    $"{Name} Fetch timed out after {RequestTimeout.TotalSeconds:0.#}s");
            } catch (HttpRequestException ex) {
                lastResult = FromHttpException(url, ex);
            } catch (Exception ex) {
                _logger?.LogError(ex, "{ProviderName} Fetch 失败: {Url}", Name, url);
                lastResult = CreateFailure(url, WebFetchFailureKind.Unknown, ex.Message);
            }

            if (!IsRetryable(lastResult) || attempt >= MaxAttempts) {
                break;
            }

            var delay = GetRetryDelay(attempt, lastResult);
            _logger?.LogWarning("{ProviderName} Fetch 第 {Attempt} 次尝试失败，{DelayMs}ms 后重试: {Error}",
                Name, attempt, (int)delay.TotalMilliseconds, lastResult.ErrorMessage);
            if (delay > TimeSpan.Zero) {
                try {
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                    throw;
                }
            }
        }

        return lastResult ?? CreateFailure(url, WebFetchFailureKind.Unknown, $"{Name} Fetch failed");
    }

    /// <summary>
    /// 核心获取逻辑（单次尝试）— 子类必须实现。基类负责可用性检查、URL 校验、超时、重试与异常包装。
    /// </summary>
    /// <param name="url">待抓取的 URL。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>获取结果。</returns>
    protected abstract Task<WebFetchResult> FetchCoreAsync(string url, CancellationToken cancellationToken);

    /// <summary>
    /// 创建失败结果 — 自动带上供应商名与失败分类。
    /// </summary>
    /// <param name="url">待抓取的 URL。</param>
    /// <param name="kind">失败分类。</param>
    /// <param name="errorMessage">面向调用方的错误消息。</param>
    /// <param name="statusCode">可选 HTTP 状态码。</param>
    /// <param name="retryAfter">可选供应商建议的重试等待时间。</param>
    /// <returns>失败结果。</returns>
    protected WebFetchResult CreateFailure(string url, WebFetchFailureKind kind, string errorMessage, int statusCode = 0, TimeSpan? retryAfter = null)
        => new(false, url, StatusCode: statusCode, ErrorMessage: errorMessage, ProviderName: Name, FailureKind: kind, RetryAfter: retryAfter);

    /// <summary>
    /// 将非成功 HTTP 响应转换为结构化失败结果 — 读取 Retry-After 并交给 <see cref="ClassifyStatusCode"/> 分类。
    /// </summary>
    /// <param name="url">待抓取的 URL。</param>
    /// <param name="response">供应商响应。</param>
    /// <returns>失败结果。</returns>
    protected WebFetchResult CreateHttpFailure(string url, HttpResponseMessage response) {
        var statusCode = response.StatusCode;
        var kind = ClassifyStatusCode(statusCode);
        return CreateFailure(url, kind, BuildHttpFailureMessage(statusCode, kind), (int)statusCode, ParseRetryAfter(response));
    }

    /// <summary>
    /// 将 HTTP 状态码映射为失败分类；子类可覆写以处理供应商特有状态码。
    /// </summary>
    /// <param name="statusCode">HTTP 状态码。</param>
    /// <returns>失败分类。</returns>
    protected virtual WebFetchFailureKind ClassifyStatusCode(HttpStatusCode statusCode) => (int)statusCode switch {
        400 => WebFetchFailureKind.InvalidRequest,
        401 => WebFetchFailureKind.AuthFailed,
        402 => WebFetchFailureKind.InsufficientBalance,
        403 => WebFetchFailureKind.PolicyBlocked,
        404 => WebFetchFailureKind.NotFound,
        408 => WebFetchFailureKind.Timeout,
        429 => WebFetchFailureKind.RateLimited,
        >= 500 => WebFetchFailureKind.Transient,
        >= 400 => WebFetchFailureKind.Unknown,
        _ => WebFetchFailureKind.Unknown
    };

    /// <summary>
    /// 构造 HTTP 失败的面向调用方文案；子类可覆写为供应商术语。
    /// </summary>
    /// <param name="statusCode">HTTP 状态码。</param>
    /// <param name="kind">失败分类。</param>
    /// <returns>错误消息。</returns>
    protected virtual string BuildHttpFailureMessage(HttpStatusCode statusCode, WebFetchFailureKind kind) => kind switch {
        WebFetchFailureKind.PolicyBlocked => $"{Name} Fetch rejected this URL by safety policy (HTTP {(int)statusCode})",
        WebFetchFailureKind.NotFound => $"{Name} Fetch could not retrieve usable content (HTTP {(int)statusCode})",
        WebFetchFailureKind.AuthFailed => $"{Name} Fetch authentication failed (HTTP {(int)statusCode})",
        WebFetchFailureKind.InsufficientBalance => $"{Name} Fetch account has insufficient balance (HTTP {(int)statusCode})",
        WebFetchFailureKind.RateLimited => $"{Name} Fetch rate limit exceeded (HTTP {(int)statusCode})",
        WebFetchFailureKind.InvalidRequest => $"{Name} Fetch rejected the request (HTTP {(int)statusCode})",
        WebFetchFailureKind.Timeout => $"{Name} Fetch timed out (HTTP {(int)statusCode})",
        WebFetchFailureKind.Transient => $"{Name} Fetch upstream error (HTTP {(int)statusCode})",
        _ => $"{Name} Fetch failed (HTTP {(int)statusCode})"
    };

    /// <summary>
    /// 判断失败结果是否值得重试（限流、超时、上游临时故障）。
    /// </summary>
    /// <param name="result">失败结果。</param>
    /// <returns>true 表示可重试。</returns>
    protected virtual bool IsRetryable(WebFetchResult result)
        => result.FailureKind is WebFetchFailureKind.RateLimited or WebFetchFailureKind.Timeout or WebFetchFailureKind.Transient;

    /// <summary>
    /// 计算下一次重试前的等待时间 — 优先使用供应商返回的 Retry-After，否则按指数退避并受最大退避限制。
    /// </summary>
    /// <param name="attempt">已失败的尝试次数（从 1 开始）。</param>
    /// <param name="result">失败结果。</param>
    /// <returns>等待时间。</returns>
    protected virtual TimeSpan GetRetryDelay(int attempt, WebFetchResult result) {
        if (result.RetryAfter is { } retryAfter) {
            if (retryAfter <= TimeSpan.Zero) {
                return TimeSpan.Zero;
            }
            return retryAfter > RetryMaxDelay ? RetryMaxDelay : retryAfter;
        }

        var baseMs = RetryBaseDelay.TotalMilliseconds;
        var maxMs = RetryMaxDelay.TotalMilliseconds;
        if (baseMs <= 0 || maxMs <= 0) {
            return TimeSpan.Zero;
        }
        var delayMs = baseMs * Math.Pow(2, Math.Max(0, attempt - 1));
        return TimeSpan.FromMilliseconds(Math.Min(delayMs, maxMs));
    }

    private WebFetchResult? ValidateUrl(string url) {
        if (string.IsNullOrWhiteSpace(url)) {
            return CreateFailure(url ?? "", WebFetchFailureKind.InvalidUrl, "URL is empty");
        }
        if (url.Length > MaxUrlLength) {
            return CreateFailure(url, WebFetchFailureKind.InvalidUrl, $"URL exceeds {MaxUrlLength} characters");
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) {
            return CreateFailure(url, WebFetchFailureKind.InvalidUrl, "URL must be an absolute HTTP/HTTPS URL");
        }
        if (!string.IsNullOrEmpty(uri.UserInfo)) {
            return CreateFailure(url, WebFetchFailureKind.InvalidUrl, "URL must not contain a username or password");
        }
        return null;
    }

    private WebFetchResult FromHttpException(string url, HttpRequestException ex) {
        if (ex.StatusCode is { } statusCode) {
            var kind = ClassifyStatusCode(statusCode);
            return CreateFailure(url, kind, BuildHttpFailureMessage(statusCode, kind), (int)statusCode);
        }
        return CreateFailure(url, WebFetchFailureKind.Transient, $"{Name} Fetch network error: {ex.Message}");
    }

    private static TimeSpan? ParseRetryAfter(HttpResponseMessage response) {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null) {
            return null;
        }
        if (retryAfter.Delta is { } delta) {
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }
        if (retryAfter.Date is { } date) {
            var dateDelta = date - DateTimeOffset.UtcNow;
            return dateDelta > TimeSpan.Zero ? dateDelta : TimeSpan.Zero;
        }
        return null;
    }

    /// <summary>
    /// 默认空实现 — 子类如有资源需要释放可覆写此方法。
    /// </summary>
    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}