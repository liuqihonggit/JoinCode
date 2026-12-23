namespace Services.Web;

/// <summary>
/// 域名安全门闸抽象基类 — 提供公共骨架：跳过开关、允许结果缓存、超时、异常/超时归 CheckFailed（fail-open）。
/// 子类只需实现 <see cref="CheckCoreAsync"/> 的供应商门闸逻辑，并声明 <see cref="Name"/>。
/// </summary>
public abstract class WebDomainGateBase : IWebDomainGate, IAsyncDisposable {
    private static readonly TimeSpan CheckTimeout = FeatureFlagCatalog.GetTimeSpan("WebDomainGate.CheckTimeoutMs");

    private readonly IWebFetchCache? _cache;
    private readonly ILogger? _logger;

    /// <summary>
    /// 初始化 <see cref="WebDomainGateBase"/> 实例。
    /// </summary>
    /// <param name="cache">可选抓取缓存，用于缓存域名预检通过结果。</param>
    /// <param name="logger">可选日志记录器，子类传入用于日志记录。</param>
    protected WebDomainGateBase(IWebFetchCache? cache = null, ILogger? logger = null) {
        _cache = cache;
        _logger = logger;
    }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public virtual int Priority => 100;

    /// <inheritdoc />
    public virtual bool IsAvailable => true;

    /// <summary>
    /// 子类可用的日志记录器。
    /// </summary>
    protected ILogger? Logger => _logger;

    /// <inheritdoc />
    public async Task<DomainCheckResult> CheckAsync(string domain, CancellationToken cancellationToken = default) {
        var skipPreflight = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.SkipWebFetchPreflight);
        if (string.Equals(skipPreflight, "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(skipPreflight, "1", StringComparison.OrdinalIgnoreCase)) {
            _logger?.LogDebug("域名预检已跳过(JCC_SKIP_WEB_FETCH_PREFLIGHT): {Domain}", domain);
            return DomainCheckResult.Allowed;
        }

        var cacheKey = $"{Name}:{domain}";
        if (_cache is not null && _cache.IsDomainCheckCached(cacheKey)) {
            _logger?.LogDebug("{GateName} 域名预检缓存命中: {Domain} = allowed", Name, domain);
            return DomainCheckResult.Allowed;
        }

        try {
            using var cts = TimeoutHelper.CreateLinkedTimeout(cancellationToken, CheckTimeout);
            var result = await CheckCoreAsync(domain, cts.Token).ConfigureAwait(false);
            if (result == DomainCheckResult.Allowed) {
                _cache?.CacheDomainCheck(cacheKey);
                _logger?.LogDebug("{GateName} 域名预检通过: {Domain}", Name, domain);
            } else if (result == DomainCheckResult.Blocked) {
                _logger?.LogWarning("{GateName} 域名门闸拦截: {Domain}", Name, domain);
            }
            return result;
        } catch (OperationCanceledException) {
            _logger?.LogWarning("{GateName} 域名预检超时: {Domain}", Name, domain);
            return DomainCheckResult.CheckFailed;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "{GateName} 域名预检异常: {Domain}", Name, domain);
            return DomainCheckResult.CheckFailed;
        }
    }

    /// <summary>
    /// 核心门闸逻辑 — 子类必须实现。基类负责跳过开关、缓存、超时与异常包装。
    /// </summary>
    /// <param name="domain">待检查的域名。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>域名检查结果（Allowed/Blocked/CheckFailed）。</returns>
    protected abstract Task<DomainCheckResult> CheckCoreAsync(string domain, CancellationToken cancellationToken);

    /// <summary>
    /// 默认空实现 — 子类如有资源需要释放可覆写此方法。
    /// </summary>
    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}