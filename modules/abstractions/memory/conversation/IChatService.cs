namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 聊天消息记录
/// </summary>
public sealed record ApiMessageRecord {
    /// <summary>获取角色。</summary>
    public required string Role { get; init; }
    /// <summary>获取内容。</summary>
    public required string Content { get; init; }
    /// <summary>获取时间戳。</summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

public interface IChatService : IAsyncDisposable {
    /// <summary>异步发送消息并返回完整响应。</summary>
    Task<string> SendMessageAsync(string message, CancellationToken cancellationToken = default);
    /// <summary>异步发送消息并返回流式响应。</summary>
    IAsyncEnumerable<string> SendMessageStreamAsync(string message, CancellationToken cancellationToken = default);
    /// <summary>异步发送消息并以事件流形式返回响应。</summary>
    IAsyncEnumerable<ChatStreamEvent> StreamWithEventsAsync(string message, CancellationToken cancellationToken = default, IEventConsumer? eventConsumer = null);
    /// <summary>异步清空对话历史。</summary>
    Task ClearHistoryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 开始新会话（会话翻页，ADR 0167 / TASK135 B1）— 生成新 sessionId，旧代消息与 transcript
    /// 原样留在磁盘，当前桶切到新代。与 <c>/clear</c> 同语义。
    /// **工具路径必须走这里**：只调 <see cref="ClearHistoryAsync"/> 会「清内存不清磁盘」，
    /// 模型对用户说已清空、下次 resume 全部回来。
    /// </summary>
    /// <param name="projectPath">新会话所属项目路径（落 meta.json）；null 用当前目录。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>新会话标识。</returns>
    Task<string> StartNewConversationAsync(string? projectPath = null, CancellationToken cancellationToken = default);
    /// <summary>异步获取消息列表。</summary>
    Task<IReadOnlyList<ApiMessageRecord>> GetMessageListAsync(CancellationToken cancellationToken = default);
    /// <summary>异步设置系统提示词。</summary>
    Task SetSystemPromptAsync(string systemPrompt, CancellationToken cancellationToken = default);

    /// <summary>
    /// 撤回最后一轮对话（SP-3 安全点）
    /// </summary>
    Task<RewindResult> RewindLastTurnAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 撤回到指定消息索引（SP-5 安全点）
    /// </summary>
    Task<RewindResult> RewindToMessageIndexAsync(int messageIndex, CancellationToken cancellationToken = default);

    /// <summary>
    /// 清空全部对话历史（SP-0 安全点）
    /// </summary>
    Task<RewindResult> RewindToStartAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 加载历史消息到当前会话（用于 /resume 恢复会话）
    /// </summary>
    Task LoadSessionMessagesAsync(IReadOnlyList<ApiMessageRecord> messages, CancellationToken cancellationToken = default);

    /// <summary>
    /// 压缩对话历史（用于 /compact 上下文压缩）
    /// 清空现有消息，将摘要作为系统消息注入
    /// </summary>
    Task CompactHistoryAsync(string summary, CancellationToken cancellationToken = default);

    /// <summary>
    /// 概括到此（/rewind summarize）— 清空当前窗口后写入一条压缩摘要消息，再按原顺序回放边界之后保留的对话消息
    /// （含 tool-call 元数据原样保留）。
    /// </summary>
    /// <param name="summary">边界之前对话的摘要正文；为空时只回放保留消息（摘要生成失败的回滚路径）。</param>
    /// <param name="preservedMessages">边界之后原样保留的对话消息。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task SummarizeHistoryUpToAsync(string? summary, IReadOnlyList<ApiMessage> preservedMessages, CancellationToken cancellationToken = default);

    /// <summary>
    /// 上下文交接切窗（DSG082）— 清空当前窗口，写入静态系统前缀 + 交接文档 + 保留的最近完整消息。
    /// </summary>
    /// <param name="handoffDocument">校验通过的交接文档。</param>
    /// <param name="preservedMessages">保留在新窗口的最近完整消息（含 tool-call 元数据）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task SwitchHandoffWindowAsync(
        string handoffDocument,
        IReadOnlyList<ApiMessage> preservedMessages,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 上下文地图切窗（DSG084）— 清空当前窗口，写入交接文档、可选 map 指针与保留消息。
    /// 默认实现复用 <see cref="SwitchHandoffWindowAsync"/> 并把指针附在交接文档末尾，
    /// 生产实现（ChatService）走独立 MapFoldHistory 操作以分条写入指针消息。
    /// </summary>
    /// <param name="handoffDocument">Reduce 生成的 8 字段交接文档。</param>
    /// <param name="mapPointer">可选 map 指针（消融臂为空）。</param>
    /// <param name="preservedMessages">保留的最近完整消息。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>切换任务。</returns>
    Task SwitchMapFoldWindowAsync(
        string handoffDocument,
        string? mapPointer,
        IReadOnlyList<ApiMessage> preservedMessages,
        CancellationToken cancellationToken = default) =>
        SwitchHandoffWindowAsync(
            string.IsNullOrWhiteSpace(mapPointer) ? handoffDocument : handoffDocument + "\n\n" + mapPointer,
            preservedMessages,
            cancellationToken);
}