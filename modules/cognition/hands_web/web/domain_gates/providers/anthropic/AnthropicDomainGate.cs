namespace Services.Web;

/// <summary>
/// Anthropic 域名安全门闸 — 调用 Anthropic 域名黑名单预检接口（domain_info，can_fetch）判断域名是否允许抓取。
/// 仅在本地抓取管道兜底时参与；跳过开关、缓存、超时与异常处理由 <see cref="WebDomainGateBase"/> 统一提供。
/// </summary>
public sealed partial class AnthropicDomainGate : WebDomainGateBase {
    private const string DomainInfoEndpoint = "https://api.anthropic.com/api/web/domain_info";
    private readonly IApiClient _apiClient;

    /// <summary>
    /// 初始化 <see cref="AnthropicDomainGate"/> 实例。
    /// </summary>
    /// <param name="apiClient">API 客户端，用于调用域名黑名单接口。</param>
    /// <param name="cache">Web 抓取缓存，用于缓存域名预检结果。</param>
    /// <param name="logger">可选日志记录器。</param>
    public AnthropicDomainGate(
        IApiClient apiClient,
        IWebFetchCache cache,
        ILogger<AnthropicDomainGate>? logger = null)
        : base(cache, logger) {
        _apiClient = apiClient;
    }

    /// <inheritdoc />
    public override string Name => "Anthropic";

    /// <inheritdoc />
    protected override async Task<DomainCheckResult> CheckCoreAsync(string domain, CancellationToken cancellationToken) {
        var response = await _apiClient.SendAsync(
            ApiRequest.Get($"{DomainInfoEndpoint}?domain={Uri.EscapeDataString(domain)}"),
            cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode) {
            Logger?.LogWarning("域名预检请求失败: {Domain}, Status={Status}", domain, response.StatusCode);
            return DomainCheckResult.CheckFailed;
        }

        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (content.Contains("\"can_fetch\":true", StringComparison.OrdinalIgnoreCase) ||
            content.Contains("\"can_fetch\": true", StringComparison.OrdinalIgnoreCase)) {
            return DomainCheckResult.Allowed;
        }

        return DomainCheckResult.Blocked;
    }
}