namespace Services.Web;

/// <summary>
/// LLM 协议侧服务器端搜索供应商模板父类 — 统一查询服务校验、提示词/工具 schema 装配、查询调用与结果提取流程。
/// 子类只声明协议支持判定、提示词与工具 schema 的具体协议格式、以及结构化元数据提取差异。
/// </summary>
public abstract class LlmWebSearchProviderBase : SearchProviderBase {
    private readonly IClockService _clock;
    private readonly IQueryService? _queryService;
    private readonly ProviderConfig? _providerConfig;

    /// <summary>
    /// 初始化 <see cref="LlmWebSearchProviderBase"/> 实例。
    /// </summary>
    /// <param name="clock">时钟服务，用于生成搜索提示词中的当前日期。</param>
    /// <param name="queryService">可选的查询服务，用于执行协议侧服务器端搜索。</param>
    /// <param name="providerConfig">可选的供应商配置，用于判断协议与读取快速模型 ID。</param>
    /// <param name="logger">可选日志记录器。</param>
    protected LlmWebSearchProviderBase(
        IClockService? clock,
        IQueryService? queryService,
        ProviderConfig? providerConfig,
        ILogger? logger = null)
        : base(logger) {
        _clock = clock ?? SystemClockService.Instance;
        _queryService = queryService;
        _providerConfig = providerConfig;
    }

    /// <summary>当前时钟服务，供子类生成提示词中的日期。</summary>
    protected IClockService Clock => _clock;

    /// <inheritdoc />
    public override bool IsAvailable => _queryService is not null
        && _providerConfig?.Definition is { } definition
        && SupportsDefinition(definition);

    /// <inheritdoc />
    protected override async Task<SearchProviderResult> SearchCoreAsync(SearchRequest request, CancellationToken cancellationToken) {
        var queryService = _queryService;
        var definition = _providerConfig?.Definition;
        if (queryService is null || definition is null) {
            return new SearchProviderResult(false, Name, [], 0, "Query service not available");
        }
        if (!SupportsDefinition(definition)) {
            return new SearchProviderResult(false, Name, [], 0, "Current provider protocol does not support server-side web search");
        }

        var chatHistory = new MessageList();
        chatHistory.AddSystemMessage(BuildSystemPrompt());
        chatHistory.AddUserMessage(BuildUserMessage(request));

        var toolSchema = BuildToolSchema(request);
        var options = new ChatOptions {
            Temperature = 0,
            MaxTokens = 4096,
            FastMode = true,
            FastModelId = definition.DefaultFastModelId,
            ExtensionData = BuildExtensionData(definition, toolSchema)
        };

        var results = await queryService.GetApiMessageContentsAsync(
            chatHistory, options, cancellationToken: cancellationToken).ConfigureAwait(false);

        var searchResults = ExtractStructuredResults(results);
        if (searchResults.Count == 0) {
            foreach (var msg in results) {
                if (string.IsNullOrEmpty(msg.Content)) continue;
                ExtractResultsFromText(msg.Content, searchResults);
            }
        }

        return new SearchProviderResult(true, Name, searchResults);
    }

    /// <summary>当前供应商定义是否走支持服务器端搜索的协议。</summary>
    /// <param name="definition">已加载的供应商定义。</param>
    protected abstract bool SupportsDefinition(IProviderDefinition definition);

    /// <summary>构建协议侧服务器端搜索的系统提示词。</summary>
    protected abstract string BuildSystemPrompt();

    /// <summary>构建协议侧服务器端搜索的工具 schema。</summary>
    /// <param name="request">统一搜索请求（含域名白名单/黑名单）。</param>
    protected abstract JsonElement BuildToolSchema(SearchRequest request);

    /// <summary>从 API 响应的结构化元数据中提取搜索结果。</summary>
    /// <param name="messages">查询服务返回的消息列表。</param>
    protected abstract List<SearchResultItem> ExtractStructuredResults(IReadOnlyList<ApiMessage> messages);

    /// <summary>构建发送给查询服务的用户消息，默认把请求查询包装成搜索指令。</summary>
    /// <param name="request">统一搜索请求。</param>
    protected virtual string BuildUserMessage(SearchRequest request)
        => $"Perform a web search for the query: {request.Query}";

    /// <summary>构建查询扩展字段，默认把工具 schema 放进 <c>web_search_tool</c>；协议字段名不同时由子类覆写。</summary>
    /// <param name="definition">当前供应商定义。</param>
    /// <param name="toolSchema">子类构建的工具 schema。</param>
    protected virtual IReadOnlyDictionary<string, JsonElement> BuildExtensionData(IProviderDefinition definition, JsonElement toolSchema)
        => new Dictionary<string, JsonElement> {
            ["web_search_tool"] = toolSchema
        };

    /// <summary>文本回退提取：从模型回复的 Markdown 链接中提取搜索结果。</summary>
    /// <param name="content">模型回复文本。</param>
    /// <param name="results">结果累积列表（自动按 URL 去重）。</param>
    protected static void ExtractResultsFromText(string content, List<SearchResultItem> results) {
        var linkRegex = new Regex(@"\[([^\]]+)\]\((https?://[^)]+)\)", RegexOptions.Compiled);
        var matches = linkRegex.Matches(content);

        foreach (Match match in matches) {
            var title = match.Groups[1].Value.Trim();
            var url = match.Groups[2].Value.Trim();

            if (results.Any(r => r.Url.Equals(url, StringComparison.OrdinalIgnoreCase)))
                continue;

            results.Add(new SearchResultItem(title, url));
        }
    }
}