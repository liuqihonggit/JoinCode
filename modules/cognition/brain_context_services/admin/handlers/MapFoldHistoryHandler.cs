namespace Core.Context;

/// <summary>
/// 上下文地图切窗处理器（DSG084）— 清空当前窗口，写入静态前缀、交接文档、可选
/// <c>[context-map: root=...]</c> 指针（含 recall_map 调用提示）与保留的最近完整消息。
/// </summary>
public sealed partial class MapFoldHistoryHandler : ServiceEntity, IChatAdminOperationHandler {
    private readonly IChatPromptManager _promptManager;
    private readonly SessionHookHelper _hookHelper;
    private readonly IFileSystem? _fs;
    private readonly ITodoService? _todoService;
    private readonly ILogger<MapFoldHistoryHandler>? _logger;

    /// <summary>初始化上下文地图切窗处理器。</summary>
    /// <param name="promptManager">聊天提示词管理器（静态前缀与提醒清理）。</param>
    /// <param name="hookHelper">会话 Hook 辅助服务。</param>
    /// <param name="fs">可选文件系统（恢复最近读取文件附件）。</param>
    /// <param name="todoService">可选 TODO 服务（恢复任务进度）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public MapFoldHistoryHandler(
        IChatPromptManager promptManager,
        SessionHookHelper hookHelper,
        IFileSystem? fs = null,
        ITodoService? todoService = null,
        ILogger<MapFoldHistoryHandler>? logger = null) {
        _promptManager = promptManager;
        _hookHelper = hookHelper;
        _fs = fs;
        _todoService = todoService;
        _logger = logger;
    }

    /// <inheritdoc />
    public ChatAdminOperation Operation => ChatAdminOperation.MapFoldHistory;

    /// <inheritdoc />
    public async Task ExecuteAsync(ChatAdminContext context, CancellationToken ct) {
        try {
            var staticPrefix = await _promptManager.GetStaticPrefixAsync().ConfigureAwait(false);

            await context.ContextManager.ClearMessagesAsync(ct).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(staticPrefix)) {
                await context.ContextManager.UpdateSystemPromptAsync(staticPrefix, ct).ConfigureAwait(false);
            }

            await context.ContextManager.AddCompactSummaryMessageAsync(
                $"[上下文交接文档]\n{context.HandoffDocument}", ct).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(context.MapPointer)) {
                // 指针单独一条 compact summary 消息：内容包含 [context-map: root=...] 与 recall_map 调用提示，
                // 下一回合模型即可按 map id 下钻；运行期指针状态解锁 recall_map 工具面。
                await context.ContextManager.AddCompactSummaryMessageAsync(
                    context.MapPointer, ct).ConfigureAwait(false);
                global::JoinCode.Abstractions.Configuration.FeatureFlags.JccContextMapRuntime.MarkPointerInjected();
            }

            foreach (var message in context.PreservedMessages) {
                await ChatMessagePersister.PersistAsync(context.ContextManager, message, ct).ConfigureAwait(false);
            }

            if (_fs is not null && context.ToolUseContext?.RecentlyReadFiles.Count > 0) {
                var fileAttachments = await context.ToolUseContext
                    .BuildPostCompactFileAttachmentsAsync(_fs, cancellationToken: ct)
                    .ConfigureAwait(false);
                if (!string.IsNullOrEmpty(fileAttachments)) {
                    await context.ContextManager.AddSystemMessageAsync(
                        $"[最近读取的文件]\n{fileAttachments}", ct).ConfigureAwait(false);
                }
            }

            if (_todoService is not null) {
                await RestoreTodoProgressAsync(context.ContextManager, ct).ConfigureAwait(false);
            }

            _promptManager.ClearCache();
            await _promptManager.ClearRemindersAsync(ct).ConfigureAwait(false);

            var sessionId = (context.ContextManager is ChatContextManager cm)
                ? cm.SessionId
                : global::JoinCode.Abstractions.Ids.SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);
            await _hookHelper.ExecuteSessionStartHookAsync(sessionId, "compact", ct).ConfigureAwait(false);
        } catch (Exception ex) {
            context.Error = ex;
        }
    }

    private async Task RestoreTodoProgressAsync(IChatContextManager contextManager, CancellationToken ct) {
        if (_todoService is null) return;
        try {
            var result = await _todoService.ListTodosAsync(includeCompleted: true, cancellationToken: ct).ConfigureAwait(false);
            if (!result.Success || result.TotalCount == 0) return;
            var completedValue = TodoStatus.Completed.ToValue();
            var sb = new StringBuilder();
            sb.AppendLine($"[任务进度恢复] 共 {result.TotalCount} 项（已完成 {result.CompletedCount}，待处理 {result.PendingCount}）：");
            foreach (var todo in result.Todos) {
                var statusMarker = todo.Status.Equals(completedValue, StringComparison.OrdinalIgnoreCase) ? "[x]" : "[ ]";
                var content = todo.Content.Length > 100 ? todo.Content.SafeTruncate(100) : todo.Content;
                sb.AppendLine($"  {statusMarker} {content} (优先级: {todo.Priority})");
            }
            await contextManager.AddSystemMessageAsync(sb.ToString(), ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[MapFoldHistoryHandler] TODO 任务进度恢复失败，不影响切窗主流程");
        }
    }
}
