namespace McpToolDispatch;

/// <summary>
/// 上下文交接档案检索工具（DSG082）— 模型在新窗口需要旧细节时按关键词或 fold_id 查阅被移出的历史；
/// 仅在 ContextHandoff 正式模式且 ContextHandoffHistorySearch=1 时暴露。
/// </summary>
[McpToolDispatch(ToolCategory.Notebook, Optional = true)]
public partial class RecallHistoryToolHandlers {
    private readonly JoinCode.Abstractions.LLM.Chat.IContextArchiveService _archiveService;
    private readonly ILogger<RecallHistoryToolHandlers>? _logger;

    /// <summary>
    /// 初始化 <see cref="RecallHistoryToolHandlers"/> 实例。
    /// </summary>
    /// <param name="archiveService">上下文档案服务。</param>
    /// <param name="logger">可选日志记录器。</param>
    public RecallHistoryToolHandlers(
        JoinCode.Abstractions.LLM.Chat.IContextArchiveService archiveService,
        ILogger<RecallHistoryToolHandlers>? logger = null) {
        _archiveService = archiveService ?? throw new ArgumentNullException(nameof(archiveService));
        _logger = logger;
    }

    /// <summary>
    /// 检索或读取被上下文交接移出的旧消息档案。
    /// </summary>
    /// <param name="query">关键词（按消息内容匹配；与 fold_id 二选一）。</param>
    /// <param name="fold_id">档案标识（读取该档案的命中片段；与 query 二选一）。</param>
    /// <param name="limit">最多返回的命中条数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>命中片段与来源 archive id；总量受 RecallMaxTokens 限制。</returns>
    [McpTool(SystemToolNameEnumConstants.RecallHistory,
        "Search or read archived conversation history replaced by a context handoff. Prefer checking archives instead of re-running failed commands.",
        "notebook")]
    public async Task<ToolResult> RecallHistoryAsync(
        [McpToolParameter("Keyword to search archived messages (omit when using fold_id)", Required = false)] string? query = null,
        [McpToolParameter("Archive id returned by context handoff (omit when using query)", Required = false)] string? fold_id = null,
        [McpToolParameter("Maximum number of matching snippets to return", Required = false)] int limit = 5,
        CancellationToken cancellationToken = default) {
        try {
            if (JoinCode.Abstractions.Configuration.FeatureFlags.JccContextHandoffMode.Mode
                != JoinCode.Abstractions.Configuration.FeatureFlags.ContextHandoffMode.Handoff) {
                return ToolResultBuilder.Error()
                    .WithText("recall_history is only available in ContextHandoff formal mode with ContextHandoffHistorySearch enabled.")
                    .Build();
            }
            if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(fold_id)) {
                return ToolResultBuilder.Error().WithText("Either query or fold_id is required.").Build();
            }

            var sessionId = global::JoinCode.Abstractions.Ids.SessionId.From("default");
            var maxHits = Math.Clamp(limit, 1, 50);
            var maxChars = Math.Max(1, JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.GetInt("ContextHandoff.RecallMaxTokens")) * 4;
            var sb = new StringBuilder();
            var hits = 0;

            if (!string.IsNullOrWhiteSpace(fold_id)) {
                var content = await _archiveService.ReadArchiveAsync(sessionId, FoldId.From(fold_id.Trim()), cancellationToken).ConfigureAwait(false);
                if (content is null) {
                    return ToolResultBuilder.Error().WithText($"Archive '{fold_id}' not found. Use recall_history with query to find archives.").Build();
                }
                AppendMatches(sb, ArchiveId.From(fold_id.Trim()), content, query, maxHits, ref hits);
                if (hits == 0) sb.AppendLine($"[{fold_id.Trim()}] (archive has no matching text; raw content follows)\n{content}");
            } else {
                var archives = await _archiveService.ListArchivesAsync(sessionId, cancellationToken).ConfigureAwait(false);
                foreach (var entry in archives.OrderByDescending(static e => e.Timestamp)) {
                    if (hits >= maxHits) break;
                    var content = await _archiveService.ReadArchiveAsync(sessionId, entry.FoldId, cancellationToken).ConfigureAwait(false);
                    if (content is not null) AppendMatches(sb, ArchiveId.From(entry.FoldId.Value), content, query, maxHits, ref hits);
                }
                if (hits == 0) {
                    return ToolResultBuilder.Success().WithText($"No archived messages matched '{query}'.").Build();
                }
            }

            var text = sb.ToString();
            if (text.Length > maxChars) {
                text = text[..maxChars] + "\n…（recall_history 已按 token 上限截断）";
                _logger?.LogWarning("[CTX-HANDOFF] recall_history truncated at {MaxChars} chars (token limit {TokenLimit})", maxChars, maxChars / 4);
            }
            return ToolResultBuilder.Success().WithText(text).Build();
        } catch (OperationCanceledException) { throw; } catch (Exception ex) {
            _logger?.LogError(ex, "recall_history failed");
            return ToolResultBuilder.Error().WithText($"recall_history failed: {ex.Message}").Build();
        }
    }

    private static void AppendMatches(
        StringBuilder sb, ArchiveId archiveId, string archiveJson, string? query,
        int maxHits, ref int hits) {
        try {
            using var document = JsonDocument.Parse(archiveJson);
            if (!document.RootElement.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array) {
                return;
            }
            var needle = query?.Trim();
            foreach (var message in messages.EnumerateArray()) {
                if (hits >= maxHits) return;
                var role = message.TryGetProperty("role", out var roleEl) ? roleEl.GetString() ?? "?" : "?";
                var content = message.TryGetProperty("content", out var contentEl) ? contentEl.GetString() ?? string.Empty : string.Empty;
                if (needle is { Length: > 0 } && !content.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
                var snippet = content.Length > 600 ? content[..600] + "…" : content;
                sb.AppendLine($"[{archiveId}] {role}: {snippet}");
                hits++;
            }
        } catch (JsonException ex) {
            sb.AppendLine($"[{archiveId}] (malformed archive: {ex.Message})");
        } catch (InvalidOperationException ex) {
            sb.AppendLine($"[{archiveId}] (malformed archive: {ex.Message})");
        }
    }
}
