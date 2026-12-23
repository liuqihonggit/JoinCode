namespace Services.Web;

/// <summary>
/// 域名安全门闸中间件 — 按优先级遍历可用 <see cref="IWebDomainGate"/>，任一拦截即短路管道。
/// Order=300 在缓存检查之后执行；门闸全部失败时不阻止（fail-open）。
/// </summary>
public sealed partial class WebDomainCheckMiddleware : ServiceEntity, IWebMiddleware {
    private readonly ImmutableArray<IWebDomainGate> _domainGates;

    /// <summary>
    /// 初始化 <see cref="WebDomainCheckMiddleware"/> 实例。
    /// </summary>
    /// <param name="domainGates">域名安全门闸集合，按 <see cref="IWebDomainGate.Priority"/> 升序执行。</param>
    public WebDomainCheckMiddleware(IEnumerable<IWebDomainGate> domainGates) {
        _domainGates = domainGates.OrderBy(g => g.Priority).ToImmutableArray();
    }

    /// <inheritdoc />
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <inheritdoc />
    public async Task InvokeAsync(WebContext context, MiddlewareDelegate<WebContext> next, CancellationToken ct) {
        if (Uri.TryCreate(context.UpgradedUrl, UriKind.Absolute, out var parsed)) {
            context.Host = parsed.Host;
            var domainCheck = DomainCheckResult.CheckFailed;

            foreach (var gate in _domainGates) {
                if (!gate.IsAvailable) continue;
                var gateResult = await gate.CheckAsync(parsed.Host, ct).ConfigureAwait(false);
                if (gateResult == DomainCheckResult.Blocked) {
                    domainCheck = DomainCheckResult.Blocked;
                    break;
                }
                if (gateResult == DomainCheckResult.Allowed) {
                    domainCheck = DomainCheckResult.Allowed;
                }
            }

            context.DomainCheckResult = domainCheck;

            if (domainCheck == DomainCheckResult.Blocked) {
                context.Result = new WebFetchResult(false, context.Url,
                    ErrorMessage: $"Domain {parsed.Host} is blocked by safety policy. This domain may contain copyrighted or harmful content.",
                    FailureKind: WebFetchFailureKind.PolicyBlocked);
                return; // 短路
            }
            // CheckFailed: 不阻止，允许继续（企业内网可能无法访问门闸服务）
        }

        await next(context, ct).ConfigureAwait(false);
    }
}