namespace Core.Context;

/// <summary>
/// 概括到此处理器 — 清空当前窗口，把边界之前的对话写成一条压缩摘要消息，再按原顺序回放边界之后保留的消息
/// （含 tool-call 元数据原样保留）。摘要为空时只回放保留消息，供摘要生成失败时回滚原对话。
/// </summary>
public sealed partial class SummarizeHistoryUpToHandler : ServiceEntity, IChatAdminOperationHandler {
    /// <summary>
    /// 摘要消息的固定前缀 — 与 <see cref="CompactHistoryHandler"/> 同走压缩摘要消息角色（isCompactSummary 标记）。
    /// </summary>
    public const string SummaryHeading = "[对话摘要（到此为止）]";

    /// <inheritdoc />
    public ChatAdminOperation Operation => ChatAdminOperation.SummarizeHistoryUpTo;

    /// <inheritdoc />
    public async Task ExecuteAsync(ChatAdminContext context, CancellationToken ct) {
        try {
            await context.ContextManager.ClearMessagesAsync(ct).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(context.Summary)) {
                await context.ContextManager.AddCompactSummaryMessageAsync(
                    $"{SummaryHeading}\n{context.Summary}", ct).ConfigureAwait(false);
            }

            foreach (var message in context.PreservedMessages) {
                await ChatMessagePersister.PersistAsync(context.ContextManager, message, ct).ConfigureAwait(false);
            }
        } catch (Exception ex) {
            context.Error = ex;
        }
    }
}
