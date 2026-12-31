
namespace Core.Context;

/// <summary>
/// 聊天服务 — 通过中间件管道执行聊天和管理操作，支持流式/事件/同步三种发送模式
/// </summary>
public partial class ChatService : IChatService {
    private readonly IChatContextManager _contextManager;
    private readonly ITranscriptService? _transcriptService;
    private readonly IToolTaskHost? _toolTaskHost;
    private readonly IToolTaskWatchdogMonitor? _watchdogMonitor;
    private readonly ILogger<ChatService>? _logger;
    private readonly IAsyncLazy<int> _initLazy;

    /// <summary>
    /// 聊天中间件管道 — 由通用 StreamMiddlewarePipeline 构建
    /// </summary>
    private readonly StreamMiddlewarePipeline<ChatMiddlewareContext, ChatStreamEvent> _middlewarePipeline;

    /// <summary>
    /// 管理操作中间件管道 — 由通用 MiddlewarePipeline 构建
    /// </summary>
    private readonly MiddlewarePipeline<ChatAdminContext> _adminPipeline;

    /// <summary>
    /// 工具执行上下文已按查询隔离（ADR 0165）— 见 <see cref="ChatQueryScope.ToolUseContext"/>，
    /// Singleton ChatService 不再持有跨查询共享实例。
    /// </summary>

    /// <summary>会话级轮次计数器（ADR 0165）— 查询开始时原子分配序号注入 scope；
    /// 并发查询各得不同序号，不与 ToolUseContext 一同隔离。</summary>
    private int _conversationTurn;

    /// <summary>
    /// 文件读取监听器订阅 — 用于追踪最近读取的文件，压缩后恢复上下文
    /// </summary>
    private readonly IDisposable? _fileReadListenerSubscription;

    /// <summary>
    /// 初始化聊天服务，注入上下文管理器、中间件管道和可选文件读取监听器
    /// </summary>
    /// <param name="contextManager">聊天上下文管理器</param>
    /// <param name="middlewarePipeline">聊天中间件管道</param>
    /// <param name="adminPipeline">管理操作中间件管道</param>
    /// <param name="fileReadListenerRegistry">文件读取监听器注册表（可选）</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="transcriptService">transcript 服务（可选）— 会话翻页要落新代 meta；null 时翻页降级为清内存</param>
    /// <param name="toolTaskHost">后台工具任务宿主（可选）— 会话翻页/清空时取消旧会话在跑任务（ADR 0227）</param>
    /// <param name="watchdogMonitor">看门狗监控（可选）— 同步清理旧会话健康态/票据（ADR 0227）</param>
    public ChatService(
        IChatContextManager contextManager,
        StreamMiddlewarePipeline<ChatMiddlewareContext, ChatStreamEvent> middlewarePipeline,
        MiddlewarePipeline<ChatAdminContext> adminPipeline,
        IFileReadListenerRegistry? fileReadListenerRegistry = null,
        ILogger<ChatService>? logger = null,
        ITranscriptService? transcriptService = null,
        IToolTaskHost? toolTaskHost = null,
        IToolTaskWatchdogMonitor? watchdogMonitor = null) {
        _contextManager = contextManager;
        _transcriptService = transcriptService;
        _toolTaskHost = toolTaskHost;
        _watchdogMonitor = watchdogMonitor;
        _middlewarePipeline = middlewarePipeline;
        _adminPipeline = adminPipeline;
        _logger = logger;

        // 对齐 TS: registerFileReadListener — 追踪最近读取的文件
        if (fileReadListenerRegistry is not null) {
            _fileReadListenerSubscription = fileReadListenerRegistry.Register(
                new FileReadTracker());
        }

        _initLazy = new AsyncLazy<int>(InitializeCoreAsync);
    }

    /// <summary>
    /// 初始化聊天服务核心组件，由 AsyncLazy 延迟调用
    /// 通过管理操作管道执行 Initialize 操作
    /// </summary>
    private async Task<int> InitializeCoreAsync() {
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.Initialize,
            ContextManager = _contextManager,
            ToolUseContext = ChatQueryScope.CurrentOrNull?.ToolUseContext ?? new ToolUseContext(),
        };
        await _adminPipeline.ExecuteAsync(context, CancellationToken.None).ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// 确保聊天服务已初始化，若未初始化则执行一次性初始化
    /// </summary>
    private async Task EnsureInitializedAsync(CancellationToken cancellationToken = default) {
        await _initLazy.GetValueAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 以纯文本流式方式发送消息，逐字符返回 AI 响应。
    /// 不支持工具调用迭代，适用于简单问答场景。
    /// 通过中间件管道执行，从 ChatStreamEvent 中提取文本内容。
    /// </summary>
    public async IAsyncEnumerable<string> SendMessageStreamAsync(string message, [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        using var queryScope = ChatQueryScope.Enter(conversationTurn: NextConversationTurn(), sessionId: _contextManager.SessionId);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatMiddlewareContext { Message = message, SpanName = "chat.send.stream", ConversationTurn = queryScope.ConversationTurn, ToolUseContext = queryScope.ToolUseContext, SessionId = queryScope.SessionId ?? SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId), QueryId = queryScope.QueryId, SkipDToTPreCheck = true };

        await foreach (var evt in _middlewarePipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false)) {
            if (evt.Type == ChatStreamEventType.Content && evt.Content is not null) {
                yield return evt.Content;
            }
        }
    }

    /// <summary>
    /// 以事件流方式发送消息，支持工具调用迭代，返回结构化事件。
    /// 每轮工具调用产生 ToolStart/ToolEnd 事件，最终产生 Done 事件。
    /// </summary>
    public async IAsyncEnumerable<ChatStreamEvent> StreamWithEventsAsync(string message, [EnumeratorCancellation] CancellationToken cancellationToken = default, IEventConsumer? eventConsumer = null) {
        using var queryScope = ChatQueryScope.Enter(conversationTurn: NextConversationTurn(), sessionId: _contextManager.SessionId);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        // 发送提醒注入 — system-reminder 形态追加到消息末尾（10 分钟冷却；与 SessionController 共享静态 Instance，
        // GUI 主链路与 TUI 回退路径互斥覆盖，冷却防双注入）
        message = SendReminderInjector.Instance.Append(message);
        var context = new ChatMiddlewareContext { Message = message, SpanName = "chat.send.events", ConversationTurn = queryScope.ConversationTurn, ToolUseContext = queryScope.ToolUseContext, SessionId = queryScope.SessionId ?? SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId), QueryId = queryScope.QueryId, EventConsumer = eventConsumer, RequireRoundGate = RoundGatePolicy.IsEnabledForChatPipeline() };

        await foreach (var evt in _middlewarePipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false)) {
            yield return evt;
        }
    }

    /// <summary>
    /// 以同步方式发送消息，等待完整响应后返回。
    /// 不支持工具调用迭代，适用于不需要流式输出的场景。
    /// 通过中间件管道执行，收集所有文本内容后返回。
    /// </summary>
    public async Task<string> SendMessageAsync(string message, CancellationToken cancellationToken = default) {
        using var queryScope = ChatQueryScope.Enter(conversationTurn: NextConversationTurn(), sessionId: _contextManager.SessionId);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatMiddlewareContext { Message = message, SpanName = "chat.send.sync", ConversationTurn = queryScope.ConversationTurn, ToolUseContext = queryScope.ToolUseContext, SessionId = queryScope.SessionId ?? SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId), QueryId = queryScope.QueryId, SkipDToTPreCheck = true };

        var responseBuilder = new StringBuilder();

        await foreach (var evt in _middlewarePipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false)) {
            if (evt.Type == ChatStreamEventType.Content && evt.Content is not null) {
                responseBuilder.Append(evt.Content);
            }
        }

        var aiResponse = responseBuilder.ToString();
        if (string.IsNullOrEmpty(aiResponse)) {
            aiResponse = "抱歉，我无法生成回复。";
        }

        // 注入提示已经由 PreChatMiddleware 作为 Content 事件流进 responseBuilder（交互流同样只出现一次），
        // 这里再拼一次会让命令输出里出现两条一模一样的 [系统提示: ...]（真机 /insights 复现）
        return aiResponse;
    }

    /// <summary>分配下一个会话轮次序号（0 起）— 并发安全，每个查询拿唯一序号。</summary>
    private int NextConversationTurn() => Interlocked.Increment(ref _conversationTurn) - 1;

    /// <summary>会话翻页/清空时取消旧会话后台任务并清看门狗状态（ADR 0227）。</summary>
    private void CancelSessionBackgroundTasks(SessionId? sessionId) {
        if (sessionId is null || sessionId.Value.IsEmpty)
            return;
        var sid = sessionId.Value;
        var cancelled = _toolTaskHost?.CancelSession(sid) ?? 0;
        _watchdogMonitor?.ClearSession(sid);
        if (cancelled > 0)
            _logger?.LogInformation("[WATCHDOG] 会话结束取消后台任务 {SessionId} count={Count}", sessionId, cancelled);
    }

    // === 管理操作 — 通过 admin 管道执行 ===

    /// <summary>
    /// 开始新会话（ADR 0167 会话翻页 / TASK135 B1）— 幂等入口：无需 transcript 服务的极简宿主
    /// 降级为清内存，语义与升级前一致。
    /// </summary>
    /// <param name="projectPath">新会话项目路径；null 用当前目录。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>新会话标识。</returns>
    public async Task<string> StartNewConversationAsync(string? projectPath = null, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        CancelSessionBackgroundTasks(_contextManager.SessionId);

        if (_transcriptService is null) {
            // 无 transcript 服务（极简宿主/测试）：没有磁盘代次可翻，退回清内存
            await ClearHistoryAsync(cancellationToken).ConfigureAwait(false);
            return _contextManager.SessionId.Value;
        }

        return await SessionEpochSwitcher.BeginNewAsync(
            _contextManager,
            _transcriptService,
            new SessionEpochOptions {
                ProjectPath = projectPath ?? Environment.CurrentDirectory,
                // 工具调用拿不到在途查询数，保守不回收（与 /clear 同一取舍）
                ReleaseOldBucket = false,
            },
            _logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 清空聊天历史记录，保留系统提示词，重置会话统计和空闲检测状态
    /// </summary>
    public async Task ClearHistoryAsync(CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        CancelSessionBackgroundTasks(_contextManager.SessionId);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.ClearHistory,
            ContextManager = _contextManager,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException(CoreErrorMessages.ClearMessageListFailed, context.Error);
    }

    /// <summary>
    /// 获取当前会话的消息列表，转换为 API 记录格式
    /// </summary>
    public async Task<IReadOnlyList<ApiMessageRecord>> GetMessageListAsync(CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.GetMessageList,
            ContextManager = _contextManager,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        return context.MessageList;
    }

    /// <summary>
    /// 更新系统提示词并持久化到上下文
    /// </summary>
    public async Task SetSystemPromptAsync(string systemPrompt, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.SetSystemPrompt,
            ContextManager = _contextManager,
            SystemPrompt = systemPrompt,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN003] 设置系统提示词失败", context.Error);
    }

    /// <summary>
    /// 撤回最后一轮对话（用户消息 + 助手回复）
    /// </summary>
    public async Task<RewindResult> RewindLastTurnAsync(CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.RewindLastTurn,
            ContextManager = _contextManager,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN004] 撤回对话失败", context.Error);
        return context.RewindResult ?? throw new InvalidOperationException("RewindResult is not set after pipeline execution.");
    }

    /// <summary>
    /// 撤回到指定消息索引位置，移除该索引之后的所有消息
    /// </summary>
    public async Task<RewindResult> RewindToMessageIndexAsync(int messageIndex, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.RewindToMessageIndex,
            ContextManager = _contextManager,
            MessageIndex = messageIndex,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN005] 撤回对话失败", context.Error);
        return context.RewindResult ?? throw new InvalidOperationException("RewindResult is not set after pipeline execution.");
    }

    /// <summary>
    /// 撤回到会话初始状态，清空所有消息并重置会话统计
    /// </summary>
    public async Task<RewindResult> RewindToStartAsync(CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.RewindToStart,
            ContextManager = _contextManager,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN006] 撤回对话失败", context.Error);
        return context.RewindResult ?? throw new InvalidOperationException("RewindResult is not set after pipeline execution.");
    }

    /// <summary>
    /// 加载历史消息到当前会话，先清空现有消息再逐条注入
    /// </summary>
    public async Task LoadSessionMessagesAsync(IReadOnlyList<ApiMessageRecord> messages, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.LoadSessionMessages,
            ContextManager = _contextManager,
            Messages = messages,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN007] 加载会话消息失败", context.Error);
    }

    /// <summary>
    /// 压缩对话历史，用摘要替代原始消息，保留系统提示词和已调用技能附件
    /// </summary>
    public async Task CompactHistoryAsync(string summary, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.CompactHistory,
            ContextManager = _contextManager,
            Summary = summary,
            ToolUseContext = ChatQueryScope.CurrentOrNull?.ToolUseContext ?? new ToolUseContext(),
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN008] 压缩对话历史失败", context.Error);
    }

    /// <summary>
    /// 概括到此（/rewind summarize）— 清空窗口后写入摘要消息并原样回放边界之后的保留消息；
    /// 摘要为空时只回放保留消息（摘要生成失败的回滚路径）。
    /// </summary>
    public async Task SummarizeHistoryUpToAsync(
        string? summary,
        IReadOnlyList<ApiMessage> preservedMessages,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.SummarizeHistoryUpTo,
            ContextManager = _contextManager,
            Summary = summary,
            PreservedMessages = preservedMessages,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN011] 概括到此切窗失败", context.Error);
    }

    /// <summary>
    /// 上下文交接切窗（DSG082）— 清空当前窗口并写入静态前缀 + 交接文档 + 保留的最近完整消息
    /// </summary>
    public async Task SwitchHandoffWindowAsync(
        string handoffDocument,
        IReadOnlyList<ApiMessage> preservedMessages,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.HandoffHistory,
            ContextManager = _contextManager,
            HandoffDocument = handoffDocument,
            PreservedMessages = preservedMessages,
            ToolUseContext = ChatQueryScope.CurrentOrNull?.ToolUseContext ?? new ToolUseContext(),
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN009] 上下文交接切窗失败", context.Error);
    }

    /// <summary>
    /// 上下文地图切窗（DSG084）— 清空当前窗口并写入静态前缀 + 交接文档 + 可选 map 指针 + 保留的最近完整消息
    /// </summary>
    public async Task SwitchMapFoldWindowAsync(
        string handoffDocument,
        string? mapPointer,
        IReadOnlyList<ApiMessage> preservedMessages,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.MapFoldHistory,
            ContextManager = _contextManager,
            HandoffDocument = handoffDocument,
            MapPointer = mapPointer,
            PreservedMessages = preservedMessages,
            ToolUseContext = ChatQueryScope.CurrentOrNull?.ToolUseContext ?? new ToolUseContext(),
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.Error is not null)
            throw new WorkflowException("[BRN010] 上下文地图切窗失败", context.Error);
    }

    /// <summary>
    /// 添加系统提醒，由 SystemReminderManager 管理生命周期
    /// </summary>
    public async Task AddSystemReminderAsync(string id, string content, int priority = 0, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.AddSystemReminder,
            ContextManager = _contextManager,
            ReminderId = ReminderId.From(id),
            ReminderContent = content,
            ReminderPriority = priority,
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 移除指定 ID 的系统提醒
    /// </summary>
    public async Task RemoveSystemReminderAsync(string id, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.RemoveSystemReminder,
            ContextManager = _contextManager,
            ReminderId = ReminderId.From(id),
        };
        await _adminPipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 释放资源 — 释放文件读取订阅,ChatInitializer 由 DI 容器自动释放
    /// </summary>
    public ValueTask DisposeAsync() {
        _fileReadListenerSubscription?.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// 文件读取追踪器 — 对齐 TS fileReadListeners
/// 追踪最近读取的文件路径，用于压缩后恢复上下文
/// </summary>
internal sealed class FileReadTracker : IFileReadListener {

    /// <summary>记录文件读取事件,追踪最近读取的文件路径</summary>
    public void OnFileRead(FileReadEventArgs e) {
        ChatQueryScope.CurrentOrNull?.ToolUseContext.RecordFileRead(e.FilePath);
    }
}