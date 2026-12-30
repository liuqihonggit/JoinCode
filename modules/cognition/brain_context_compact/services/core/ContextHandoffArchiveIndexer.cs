namespace Core.Context.Compact;

/// <summary>
/// 交接档案索引器（DSG082）— 切换前把被替换消息写入上下文档案（与现有 recall 工具同用 default 桶）。
/// </summary>
public sealed partial class ContextHandoffArchiveIndexer : ServiceEntity, IContextHandoffArchiveIndexer {
    private readonly JoinCode.Abstractions.LLM.Chat.IContextArchiveService? _archiveService;
    private readonly ILogger<ContextHandoffArchiveIndexer>? _logger;

    /// <summary>
    /// 初始化 <see cref="ContextHandoffArchiveIndexer"/> 实例。
    /// </summary>
    /// <param name="archiveService">上下文档案服务（可选；缺失时存档失败，调用方回退 Legacy）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public ContextHandoffArchiveIndexer(
        JoinCode.Abstractions.LLM.Chat.IContextArchiveService? archiveService = null,
        ILogger<ContextHandoffArchiveIndexer>? logger = null) {
        _archiveService = archiveService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<ArchiveId?> ArchiveAsync(
        SessionId sessionId,
        IReadOnlyList<ApiMessage> archivedMessages,
        string handoffDocument,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(archivedMessages);
        if (_archiveService is null) {
            Diag.WriteLine($"[CTX-HANDOFF] 档案服务不可用，拒绝切窗 session={sessionId.Value}");
            return null;
        }

        try {
            // 与现有 RecallToolHandlers / ContextFoldExecutor 一致，统一落 default 档案桶，recall_history 可直接检索。
            var foldId = await _archiveService.SaveFoldArchiveAsync(
                global::JoinCode.Abstractions.Ids.SessionId.From("default"), archivedMessages, handoffDocument, cancellationToken).ConfigureAwait(false);
            return ArchiveId.From(foldId.Value);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[CTX-HANDOFF] 旧消息存档失败 session={SessionId}", sessionId.Value);
            return null;
        }
    }
}
