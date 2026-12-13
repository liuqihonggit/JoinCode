namespace Core.Context;

/// <summary>
/// 预处理中间件 — 文件上下文、预处理、执行设置、历史快照
/// 对应原 ChatService.PrepareSendContextAsync + yield PromptInjectionInfo
/// 遥测已统一到管道 onPreExecute/onPostExecute 回调
/// </summary>
public sealed partial class PreChatMiddleware : ServiceEntity, IChatMiddleware {

    /// <summary>
    /// 初始化预处理中间件
    /// </summary>
    /// <param name="contextManager">聊天上下文管理器</param>
    /// <param name="preprocessor">聊天预处理器</param>
    /// <param name="fileContextService">文件上下文服务</param>
    /// <param name="optionsFactory">聊天选项工厂</param>
    /// <param name="emptyResponseTracker">空响应追踪器</param>
    /// <param name="logger">可选日志记录器</param>
    public PreChatMiddleware(IChatContextManager contextManager, IChatPreprocessor preprocessor, IChatFileContextService fileContextService, IChatOptionsFactory optionsFactory, IEmptyResponseTracker emptyResponseTracker, ILogger<PreChatMiddleware>? logger = null) {
        _contextManager = contextManager;
        _preprocessor = preprocessor;
        _fileContextService = fileContextService;
        _optionsFactory = optionsFactory;
        _emptyResponseTracker = emptyResponseTracker;
        _logger = logger;
    }
    private readonly IChatContextManager _contextManager;
    private readonly IChatPreprocessor _preprocessor;
    private readonly IChatFileContextService _fileContextService;
    private readonly IChatOptionsFactory _optionsFactory;
    private readonly IEmptyResponseTracker _emptyResponseTracker;
    private readonly ILogger<PreChatMiddleware>? _logger;


    /// <summary>
    /// 处理聊天事件流：文件上下文 → 预处理 → 执行设置 → 历史快照 → yield 注入信息 → 调用下游
    /// </summary>
    public async IAsyncEnumerable<ChatStreamEvent> InvokeAsync(
        ChatMiddlewareContext context,
        StreamMiddlewareDelegate<ChatMiddlewareContext, ChatStreamEvent> next,
        [EnumeratorCancellation] CancellationToken ct) {
        _logger?.LogInformation("正在发送聊天消息");

        _emptyResponseTracker.Reset();

        context.Timing.StartTotal();
        context.Timing.StartPreprocess();

        _fileContextService.UpdateFileContext(context.Message);

        // 斜杠命令走 SendMessageAsync（chat.send.sync）时，消息是内部提示词，不是用户输入：
        // 关键词/同义词工作流会改写提示词并把「已注入 X 提示词」当正文显示（/insights 曾把系统提示当洞察）。
        // 只对用户发起的流式/事件路径做关键词分析。
        var isUserInitiated = !string.Equals(context.SpanName, "chat.send.sync", StringComparison.Ordinal);
        var preprocessResult = isUserInitiated
            ? await _preprocessor.AnalyzeAndInjectAsync(context.Message, ct).ConfigureAwait(false)
            : new PreprocessResult { KeywordResult = new(), SynonymInjectionIds = [] };
        await _preprocessor.PrepareContextAsync(context.Message, context.IsDryRun, ct).ConfigureAwait(false);
        context.PreprocessResult = preprocessResult;

        context.ExecutionSettings = _optionsFactory.Create();
        context.PromptSnapshot = await _contextManager.RecordPromptStateAsync(context.AgentId, ct).ConfigureAwait(false);

        context.Timing.StopPreprocess();

        if (!string.IsNullOrEmpty(preprocessResult.PromptInjectionInfo)) {
            yield return ChatStreamEvent.Text(preprocessResult.PromptInjectionInfo + "\n\n");
        }

        if (!string.IsNullOrEmpty(context.ModalityMismatchInjection)) {
            yield return ChatStreamEvent.Text(context.ModalityMismatchInjection + "\n");
        }

        // TASK071 hooks-③ — UserPromptSubmit hook 的 additionalContext 上屏（engine pre-hook 设置）
        if (!string.IsNullOrEmpty(context.UserPromptSubmitInjection)) {
            yield return ChatStreamEvent.Text(context.UserPromptSubmitInjection + "\n");
        }

        // TASK130-A5 — hook 的 systemMessage 走旁白通道：只上屏、不进助手正文、不进上下文历史
        //（对齐基准 hook_system_message attachment；此前该字段解析后无人消费）
        if (context.UserPromptSubmitSystemNotices is { Count: > 0 } notices) {
            foreach (var notice in notices) {
                yield return ChatStreamEvent.SystemNotice(notice);
            }
        }

        await foreach (var evt in next(context, ct).ConfigureAwait(false)) {
            yield return evt;
        }
    }
}