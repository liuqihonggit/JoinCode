namespace Services.Web;

/// <summary>
/// Anthropic web_search 供应商 — 复用 Anthropic 协议的 web_search_20250305 服务端工具链路。
/// 当前 LLM 采用 Anthropic 协议且存在查询服务时可用；端点不支持该工具时由 <see cref="SearchProviderCoordinator"/> 继续尝试下一供应商。
/// 优先级 500，由 <see cref="AnthropicWebSearchCore"/> 提供共享逻辑。
/// </summary>
public sealed partial class AnthropicSearchProvider : SearchProviderBase {
    private static readonly int DefaultPriority = FeatureFlagCatalog.GetInt("AnthropicSearchProvider.DefaultPriority"); // yaml默认 500

    private readonly IQueryService? _queryService;
    private readonly ProviderConfig? _providerConfig;
    private readonly IClockService _clock;

    /// <summary>
    /// 初始化 <see cref="AnthropicSearchProvider"/> 实例。
    /// </summary>
    /// <param name="clock">时钟服务，用于生成搜索提示词中的当前日期。</param>
    /// <param name="queryService">可选的查询服务，用于执行 Anthropic web_search。</param>
    /// <param name="providerConfig">可选的供应商配置，用于判断当前协议与读取快速模型 ID。</param>
    /// <param name="logger">可选日志记录器。</param>
    public AnthropicSearchProvider(
        IClockService? clock = null,
        IQueryService? queryService = null,
        ProviderConfig? providerConfig = null,
        ILogger<AnthropicSearchProvider>? logger = null)
        : base(logger) {
        _clock = clock ?? SystemClockService.Instance;
        _queryService = queryService;
        _providerConfig = providerConfig;
    }

    /// <inheritdoc />
    public override string Name => "Anthropic";

    /// <inheritdoc />
    public override int Priority => DefaultPriority;

    /// <inheritdoc />
    public override bool IsAvailable =>
        _providerConfig is { Definition: { Protocol: ProtocolKind.Anthropic } } && _queryService is not null;

    /// <inheritdoc />
    protected override async Task<SearchProviderResult> SearchCoreAsync(SearchRequest request, CancellationToken cancellationToken) {
        var providerConfig = _providerConfig;
        var queryService = _queryService;
        var definition = providerConfig?.Definition;
        if (providerConfig is null || queryService is null || definition is null) {
            return new SearchProviderResult(false, Name, [], 0, "Query service not available");
        }
        if (definition.Protocol != ProtocolKind.Anthropic) {
            return new SearchProviderResult(false, Name, [], 0, "Current provider protocol does not support server-side web search");
        }

        var chatHistory = new MessageList();
        chatHistory.AddSystemMessage(AnthropicWebSearchCore.BuildSystemPrompt(_clock));
        chatHistory.AddUserMessage($"Perform a web search for the query: {request.Query}");

        var webSearchToolSchema = AnthropicWebSearchCore.BuildToolSchema(request.AllowedDomains, request.BlockedDomains);
        var options = new ChatOptions {
            Temperature = 0,
            MaxTokens = 4096,
            FastMode = true,
            FastModelId = definition.DefaultFastModelId,
            ExtensionData = new Dictionary<string, JsonElement> {
                ["web_search_tool"] = webSearchToolSchema
            }
        };

        var results = await queryService.GetApiMessageContentsAsync(
            chatHistory, options, cancellationToken: cancellationToken).ConfigureAwait(false);

        var searchResults = AnthropicWebSearchCore.ExtractResultsFromMetadata(results);
        if (searchResults.Count == 0) {
            foreach (var msg in results) {
                if (string.IsNullOrEmpty(msg.Content)) continue;
                AnthropicWebSearchCore.ExtractResultsFromText(msg.Content, searchResults);
            }
        }

        return new SearchProviderResult(true, Name, searchResults);
    }
}
