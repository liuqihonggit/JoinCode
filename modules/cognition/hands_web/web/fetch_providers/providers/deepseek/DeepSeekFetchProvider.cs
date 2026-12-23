namespace Services.Web;

/// <summary>
/// DeepSeek 网页获取供应商 — POST https://api.deepseek.com/v1/tools/fetch
/// 供应商差异（端点、Bearer 鉴权、请求/响应 DTO、8192 URL 上限）由本子类声明；
/// URL 校验、超时、重试退避、HTTP 状态分类与异常包装由 <see cref="WebFetchProviderBase"/> 统一提供。
/// API key 通过环境变量 DEEPSEEK_API_KEY 配置，与 <see cref="DeepSeekSearchProvider"/> 共享同一 API Key。
/// </summary>
public sealed partial class DeepSeekFetchProvider : WebFetchProviderBase {
    private const string Endpoint = "https://api.deepseek.com/v1/tools/fetch";
    private const string DefaultApiKeyEnvVar = "DEEPSEEK_API_KEY";

    private readonly IApiClient _apiClient;
    private readonly string? _apiKey;

    /// <summary>
    /// 初始化 <see cref="DeepSeekFetchProvider"/> 实例。
    /// </summary>
    /// <param name="apiClient">API 客户端，用于执行 HTTP 请求。</param>
    /// <param name="config">统一配置入口，读 searchProviders.deepseek.apiKeyEnvVar（未命中回退 <c>DEEPSEEK_API_KEY</c>）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public DeepSeekFetchProvider(
        IApiClient apiClient,
        IConfigRoot config,
        ILogger<DeepSeekFetchProvider>? logger = null)
        : base(logger) {
        _apiClient = apiClient;
        var envVarName = SearchProviderConfigHelper.ResolveEnvVar(config, "deepseek", "apiKeyEnvVar", DefaultApiKeyEnvVar);
        _apiKey = Environment.GetEnvironmentVariable(envVarName);
    }

    /// <inheritdoc />
    public override string Name => "DeepSeek";

    /// <inheritdoc />
    public override bool IsAvailable => !string.IsNullOrWhiteSpace(_apiKey);

    /// <inheritdoc />
    protected override int MaxUrlLength => 8192;

    /// <inheritdoc />
    protected override string? UnavailableReason => string.IsNullOrWhiteSpace(_apiKey) ? "DEEPSEEK_API_KEY not configured" : null;

    /// <inheritdoc />
    protected override string BuildHttpFailureMessage(HttpStatusCode statusCode, WebFetchFailureKind kind)
        => kind == WebFetchFailureKind.AuthFailed
            ? $"DeepSeek Fetch authentication failed (HTTP {(int)statusCode}); check DEEPSEEK_API_KEY"
            : base.BuildHttpFailureMessage(statusCode, kind);

    /// <inheritdoc />
    protected override async Task<WebFetchResult> FetchCoreAsync(string url, CancellationToken cancellationToken) {
        var apiKey = _apiKey ?? "";
        var dto = new DeepSeekFetchRequestDto { Url = url };
        var body = JsonSerializer.Serialize(dto, DeepSeekFetchJsonContext.Default.DeepSeekFetchRequestDto);

        var apiRequest = new ApiRequest {
            Method = HttpMethod.Post,
            Path = Endpoint,
            Body = body,
            Headers = new Dictionary<string, string> { ["Authorization"] = $"Bearer {apiKey}" },
            SkipRetry = true
        };
        var response = await _apiClient.SendAsync(apiRequest, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            Logger?.LogWarning("DeepSeek Fetch 失败: {Url}, Status={Status}", url, (int)response.StatusCode);
            return CreateHttpFailure(url, response);
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        DeepSeekFetchResponseDto? result;
        try {
            result = JsonSerializer.Deserialize(json, DeepSeekFetchJsonContext.Default.DeepSeekFetchResponseDto);
        } catch (JsonException ex) {
            return CreateFailure(url, WebFetchFailureKind.InvalidResponse,
                $"DeepSeek Fetch returned invalid JSON: {ex.Message}", statusCode: 200);
        }

        if (result is null) {
            return CreateFailure(url, WebFetchFailureKind.InvalidResponse,
                "DeepSeek Fetch returned an empty response", statusCode: 200);
        }

        var content = result.Content ?? "";
        if (string.IsNullOrEmpty(content)) {
            return CreateFailure(url, WebFetchFailureKind.EmptyContent,
                "DeepSeek Fetch returned empty content", statusCode: 200);
        }

        var title = result.Title ?? "";
        var fullContent = string.IsNullOrEmpty(title) ? content : $"# {title}\n\n{content}";
        var bytes = Encoding.UTF8.GetByteCount(fullContent);

        return new WebFetchResult(
            true, url,
            Content: fullContent,
            ContentType: "text/markdown",
            Bytes: bytes,
            StatusCode: 200,
            StatusText: "OK",
            ProviderName: Name);
    }
}

internal sealed record DeepSeekFetchRequestDto {
    /// <summary>待获取的页面 URL，最多 8192 字符。</summary>
    [JsonPropertyName("url")]
    public string Url { get; init; } = "";
}

internal sealed record DeepSeekFetchResponseDto {
    /// <summary>页面标题，不可用时为空字符串。</summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>页面内容，Markdown 格式。</summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }
}

[JsonSourceGenerationOptions(WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DeepSeekFetchRequestDto))]
[JsonSerializable(typeof(DeepSeekFetchResponseDto))]
internal sealed partial class DeepSeekFetchJsonContext : JsonSerializerContext;