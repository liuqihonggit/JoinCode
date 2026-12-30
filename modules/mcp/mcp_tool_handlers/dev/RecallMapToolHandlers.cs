namespace McpToolDispatch;

/// <summary>
/// 上下文地图按需检索工具（DSG084 / ADR 0266）— 不进 tools 字段；压缩切窗注入 map 指针后
/// 由聊天记录追加公告送达，模型用 <c>jcc tool call recall_map</c> 调用。
/// 支持 map_id 下钻摘要/子节点、按 id 读原文片段与关键词检索，返回受 ContextMapRetrieval.MaxTokens 限制。
/// </summary>
[McpToolDispatch(ToolCategory.Notebook, Optional = true)]
public partial class RecallMapToolHandlers {
    private readonly RecallMapReader _reader;
    private readonly IChatContextManager? _contextManager;
    private readonly ILogger<RecallMapToolHandlers>? _logger;

    /// <summary>初始化上下文地图检索处理器。</summary>
    /// <param name="store">上下文 map 索引存储。</param>
    /// <param name="contextManager">当前会话上下文（取 SessionId）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public RecallMapToolHandlers(
        IContextMapIndexStore store,
        IChatContextManager? contextManager = null,
        ILogger<RecallMapToolHandlers>? logger = null) {
        _reader = new RecallMapReader(store ?? throw new ArgumentNullException(nameof(store)));
        _contextManager = contextManager;
        _logger = logger;
    }

    /// <summary>
    /// 按 map_id 下钻 map 节点摘要/子节点，或按 read=true 读回被归档的原文片段；省略 map_id 时列出当前根与上次会话入口。
    /// </summary>
    /// <param name="map_id">节点标识（裸 map-... 或 map[...] 形式）；省略为列表入口。</param>
    /// <param name="read">为 true 时返回该节点的原始消息片段。</param>
    /// <param name="query">摘要/原文关键词检索；与 map_id 同时给出时过滤原文片段。</param>
    /// <param name="limit">最大命中条数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>检索结果文本。</returns>
    [McpTool(SystemToolNameEnumConstants.RecallMap,
        "Read the session context map by map_id (root summary, child ids, or original message fragments) to recover archived details; omit map_id to list the current root and last archived session.",
        "notebook")]
    public async Task<ToolResult> RecallMapAsync(
        [McpToolParameter("Map node id in bare map-... or map[...] form; omit to list current root and last session entry", Required = false)] string? map_id = null,
        [McpToolParameter("When true and map_id is given, return original archived message fragments from that node", Required = false)] bool read = false,
        [McpToolParameter("Keyword to search map summaries and archived message text", Required = false)] string? query = null,
        [McpToolParameter("Maximum number of results", Required = false)] int limit = 5,
        CancellationToken cancellationToken = default) {
        try {
            if (!JccAiContextMapMode.Retrieval) {
                return ToolResultBuilder.Error().WithText("recall_map is disabled (ContextMapRetrieval=0).").Build();
            }
            var sessionId = _contextManager?.SessionId ?? SessionId.From("default");
            var maxChars = Math.Max(1, FeatureFlagCatalog.GetInt("ContextMapRetrieval.MaxTokens")) * 4;
            var text = await _reader.ReadAsync(sessionId, MapId.From(map_id), read, query, limit, cancellationToken).ConfigureAwait(false);
            if (text.Length > maxChars) {
                text = text[..maxChars] + "\n…（recall_map 已按 token 上限截断）";
                _logger?.LogWarning("[CTX-MAP] recall_map truncated at {MaxChars} chars", maxChars);
            }
            return ToolResultBuilder.Success().WithText(text).Build();
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "recall_map failed");
            return ToolResultBuilder.Error().WithText($"recall_map failed: {ex.Message}").Build();
        }
    }
}