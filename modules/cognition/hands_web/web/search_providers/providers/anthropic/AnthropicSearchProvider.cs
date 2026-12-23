namespace Services.Web;

/// <summary>
/// Anthropic web_search 供应商 — 复用 Anthropic 协议的 web_search_20250305 服务端工具链路。
/// 公共流程（查询服务校验、提示词装配、调用与结果提取）由 <see cref="LlmWebSearchProviderBase"/> 提供，
/// 本类只声明 Anthropic 协议判定、提示词与工具 schema 以及元数据提取差异。
/// </summary>
public sealed partial class AnthropicSearchProvider : LlmWebSearchProviderBase {
    private static readonly int DefaultPriority = FeatureFlagCatalog.GetInt("AnthropicSearchProvider.DefaultPriority"); // yaml默认 500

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
        : base(clock, queryService, providerConfig, logger) { }

    /// <inheritdoc />
    public override string Name => "Anthropic";

    /// <inheritdoc />
    public override int Priority => DefaultPriority;

    /// <inheritdoc />
    protected override bool SupportsDefinition(IProviderDefinition definition)
        => definition.Protocol == ProtocolKind.Anthropic;

    /// <inheritdoc />
    protected override string BuildSystemPrompt()
        => AnthropicWebSearchCore.BuildSystemPrompt(Clock);

    /// <inheritdoc />
    protected override JsonElement BuildToolSchema(SearchRequest request)
        => AnthropicWebSearchCore.BuildToolSchema(request.AllowedDomains, request.BlockedDomains);

    /// <inheritdoc />
    protected override List<SearchResultItem> ExtractStructuredResults(IReadOnlyList<ApiMessage> messages)
        => AnthropicWebSearchCore.ExtractResultsFromMetadata(messages);
}