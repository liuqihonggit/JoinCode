namespace Core.Context;

/// <summary>
/// 按角色把 <see cref="ApiMessage"/> 回写 <see cref="IChatContextManager"/> — 会话持久化的单一实现。
/// <para>
/// ChatService 路径（QueryLoopMiddleware）与 mainAgent 路径（SessionController）此前各有一份
/// 几乎相同的 switch；合并后工具轮次语义只维护一处，新增角色只改这里。
/// </para>
/// </summary>
public static class ChatMessagePersister {
    /// <summary>回写单条消息 — assistant(tool_call) 走工具调用消息、tool 走工具结果消息。</summary>
    /// <param name="contextManager">目标上下文管理器。</param>
    /// <param name="message">待回写的消息。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task PersistAsync(IChatContextManager contextManager, ApiMessage message, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(contextManager);
        ArgumentNullException.ThrowIfNull(message);

        switch (message.Role) {
            case MessageRole.Assistant when message.Metadata.Count > 0:
                await contextManager.AddAssistantToolCallMessageAsync(message.Content, message.Metadata, ct).ConfigureAwait(false);
                break;
            case MessageRole.Assistant:
                if (!string.IsNullOrWhiteSpace(message.Content))
                    await contextManager.AddAssistantMessageAsync(message.Content, ct).ConfigureAwait(false);
                break;
            case MessageRole.Tool:
                await contextManager.AddToolResultMessageAsync(
                    message.Content ?? string.Empty,
                    message.Metadata,
                    message.ContentBlocks.Count > 0 ? message.ContentBlocks : null,
                    ct).ConfigureAwait(false);
                break;
            case MessageRole.System:
                await contextManager.AddSystemMessageAsync(message.Content ?? string.Empty, ct).ConfigureAwait(false);
                break;
            case MessageRole.User:
                await contextManager.AddUserMessageAsync(message.Content ?? string.Empty, cancellationToken: ct).ConfigureAwait(false);
                break;
            default:
                break;
        }
    }

    /// <summary>回写消息增量 — 从 <paramref name="delta"/> 的 <paramref name="skip"/> 条之后开始；临时投影不落库。</summary>
    public static async Task PersistDeltaAsync(IChatContextManager contextManager, IReadOnlyList<ApiMessage> delta, int skip, CancellationToken ct) {
        for (var i = skip; i < delta.Count; i++) {
            var message = delta[i];
            if (message.Role == MessageRole.User && IsTransientProjection(message.Content)) {
                Diag.WriteLine("[TRANSIENT-PROJECTION] 持久化增量跳过临时感知/后台摘要");
                continue;
            }

            await PersistAsync(contextManager, message, ct).ConfigureAwait(false);
        }
    }

    /// <summary>判断是否临时投影（后台摘要 / 感知摘要）— 只服务当轮，不写入历史。</summary>
    /// <param name="content">消息内容。</param>
    /// <returns>临时投影返回 true。</returns>
    public static bool IsTransientProjection(string? content) =>
        content?.StartsWith(IBackgroundStatusDigest.MessageOpenTag, StringComparison.Ordinal) == true
        || content?.StartsWith(PerceptionMessageTags.OpenTag, StringComparison.Ordinal) == true;
}