namespace Core.Context;

/// <summary>
/// 对话管道计时数据 — 追踪每轮对话各阶段耗时
/// </summary>
public sealed class ChatTiming {
    private readonly System.Diagnostics.Stopwatch _total = new();
    private readonly System.Diagnostics.Stopwatch _preprocess = new();
    private readonly System.Diagnostics.Stopwatch _llmCall = new();
    private readonly System.Diagnostics.Stopwatch _postProcess = new();

    /// <summary>LLM 首 token 延迟（毫秒）</summary>
    public long FirstTokenLatencyMs { get; set; }

    /// <summary>LLM 调用总耗时（毫秒）</summary>
    public long LlmTotalMs => _llmCall.ElapsedMilliseconds;

    /// <summary>预处理耗时（毫秒）</summary>
    public long PreprocessMs => _preprocess.ElapsedMilliseconds;

    /// <summary>后处理耗时（毫秒）</summary>
    public long PostProcessMs => _postProcess.ElapsedMilliseconds;

    /// <summary>总耗时（毫秒）</summary>
    public long TotalMs => _total.ElapsedMilliseconds;

    /// <summary>LLM 调用次数（工具调用迭代）</summary>
    public int LlmCallCount { get; set; }

    /// <summary>开始总计时</summary>
    public void StartTotal() => _total.Restart();
    /// <summary>停止总计时</summary>
    public void StopTotal() => _total.Stop();
    /// <summary>开始预处理计时</summary>
    public void StartPreprocess() => _preprocess.Restart();
    /// <summary>停止预处理计时</summary>
    public void StopPreprocess() => _preprocess.Stop();
    /// <summary>开始 LLM 调用计时</summary>
    public void StartLlmCall() => _llmCall.Restart();
    /// <summary>停止 LLM 调用计时</summary>
    public void StopLlmCall() => _llmCall.Stop();
    /// <summary>开始后处理计时</summary>
    public void StartPostProcess() => _postProcess.Restart();
    /// <summary>停止后处理计时</summary>
    public void StopPostProcess() => _postProcess.Stop();

    /// <summary>
    /// 格式化计时摘要 — 用于 CLI 输出
    /// </summary>
    /// <param name="usage">可选 token 用量 — 传入时追加前缀缓存统计（省钱刚需可见性）</param>
    public string FormatSummary(TokenUsage? usage = null) {
        var base_summary = $"[Timing] 总耗时={TotalMs}ms | 预处理={PreprocessMs}ms | LLM={LlmTotalMs}ms(首token={FirstTokenLatencyMs}ms, 调用{LlmCallCount}次) | 后处理={PostProcessMs}ms";
        if (usage is null)
            return base_summary;
        return $"{base_summary} | 缓存=创建{usage.CacheCreationInputTokens},读取{usage.CacheReadInputTokens}";
    }
}

/// <summary>
/// 中间件共享上下文 — 携带管道各阶段的状态
/// </summary>
public sealed class ChatMiddlewareContext {
    // === 输入 ===

    /// <summary>
    /// 用户发送的消息
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// 干运行模式 — 不持久化对话历史、不写入助手回复
    /// 由 PreviewChatMiddleware 设置，也可由调用方初始化
    /// </summary>
    public bool IsDryRun { get; set; }

    /// <summary>
    /// 遥测 Span 名称 — 不同发送方法使用不同名称（如 "chat.send.events"、"chat.send.stream"、"chat.send.sync"）
    /// </summary>
    public string SpanName { get; init; } = "chat.send.events";

    /// <summary>
    /// 当前会话 ID — 由 ChatService 在创建 context 时从 ContextManager 获取，供 DiagnosticLogRecorder 等中间件用作目录名
    /// </summary>
    public SessionId SessionId { get; init; } = SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);

    /// <summary>
    /// 当前查询 ID（ADR 0165）— 由 ChatService 从 <c>ChatQueryScope</c> 带入，供 transcript 旁路等
    /// 按查询隔离的写路径使用。null 表示无查询身份（极简宿主/测试直连）。
    /// </summary>
    public QueryId? QueryId { get; init; }

    /// <summary>
    /// 当前代理标识 — null 表示主代理，子代理设为唯一 ID。用于缓存破坏检测按 agent 隔离基线。
    /// </summary>
    public AgentId? AgentId { get; init; }

    /// <summary>
    /// 当前对话轮次号 — 由 ChatService 在创建 context 时设置
    /// </summary>
    public int ConversationTurn { get; init; }

    /// <summary>
    /// 事件消费者 — 由 SessionController 传入，供 PostSampling 回调（如 PromptSuggestionCallback）
    /// 将结果转发到 NDJSON 输出。null 时 PostSampling 回调无法触发 IEventConsumer 回调。
    /// </summary>
    public IEventConsumer? EventConsumer { get; init; }

    // === PreChatMiddleware 填充 ===

    /// <summary>
    /// 模态不匹配注入文本 — ModalityValidationMiddleware 检测到模态不匹配时设置，
    /// PreChatMiddleware 在注入系统提示时追加此内容，引导 LLM 调用 AskUserQuestion
    /// </summary>
    public string? ModalityMismatchInjection { get; set; }

    /// <summary>UserPromptSubmit hook 的 additionalContext 注入（TASK071 hooks-③ — 对齐 TS
    /// processUserInput.ts additionalContext；ChatTelemetryPreHook 设置，PreChatMiddleware 消费上屏）。</summary>
    public string? UserPromptSubmitInjection { get; set; }

    /// <summary>UserPromptSubmit hook 的 systemMessage 旁白（TASK130-A5 — 与
    /// <see cref="UserPromptSubmitInjection"/> 的区别：注入进模型上下文，旁白只上屏；
    /// ChatTelemetryPreHook 设置，PreChatMiddleware 投影为 <c>SystemNotice</c> 事件）。</summary>
    public IReadOnlyList<string> UserPromptSubmitSystemNotices { get; set; } = [];

    /// <summary>
    /// 预处理结果 — 关键词分析、同义词注入、提示注入信息
    /// </summary>
    public PreprocessResult? PreprocessResult { get; set; }

    /// <summary>
    /// LLM 执行设置 — 温度、最大 token、工具选择等
    /// </summary>
    public ChatOptions? ExecutionSettings { get; set; }

    /// <summary>
    /// 提示状态快照 — 用于缓存检测
    /// </summary>
    public PromptStateSnapshot? PromptSnapshot { get; set; }

    /// <summary>
    /// 遥测 Span — 跟踪整个聊天请求
    /// </summary>
    public ITelemetrySpan? Span { get; set; }

    // === QueryLoopMiddleware 填充 ===

    /// <summary>
    /// 是否启用轮次闸门 — 由 ChatService 按 JCC_ROUND_GATE 解析（仅显式 on 时启用），
    /// QueryLoopMiddleware 在无工具调用收尾时据此拦截并要求调用 round_gate。
    /// </summary>
    public bool RequireRoundGate { get; init; }

    /// <summary>
    /// 跳过 D-ToT 确定性前置检查 — 由 ChatService 的一次性接口（SendMessageAsync / SendMessageStreamAsync）设置。
    /// 这些调用承载斜杠命令或压缩摘要等内部提示词，不是用户任务输入，不能被追问门截断，也不能污染会话快照。
    /// </summary>
    public bool SkipDToTPreCheck { get; init; }

    /// <summary>
    /// 工具调用总次数
    /// </summary>
    public int TotalToolCalls { get; set; }

    /// <summary>
    /// 子代理事件通道 — QueryLoopMiddleware 在回合开始时创建。
    /// 排空侧由 QueryLoop 显式读取（AsyncLocal 在异步迭代器内跨 yield 不可见，禁止走环境态）；
    /// 发射侧由 QueryEngine 工具执行进入 <see cref="SubAgentEventChannel.EnterScope"/> 作用域，
    /// 供深层 Agent 中间件经 Current 发射。嵌套子代理的 QueryLoop 会覆盖为自己的新通道实现隔离。
    /// </summary>
    public SubAgentEventChannel? SubAgentEvents { get; set; }

    /// <summary>
    /// 最终 token 用量
    /// </summary>
    public TokenUsage? FinalUsage { get; set; }

    /// <summary>
    /// 最终模型 ID
    /// </summary>
    public string? FinalModelId { get; set; }

    // === LoopInterventionMiddleware 填充 ===

    /// <summary>
    /// 循环检测触发次数 — 由 LoopInterventionMiddleware 设置，供上层判断漏斗级别
    /// </summary>
    public int LoopTriggerCount { get; set; }

    /// <summary>
    /// 当前 TODO 表完成数 — 循环检测触发时的快照
    /// </summary>
    public int CurrentCompletedTodoCount { get; set; }

    /// <summary>
    /// 上次循环检测时的 TODO 表完成数 — 用于判断任务是否推进
    /// </summary>
    public int PreviousCompletedTodoCount { get; set; }

    /// <summary>
    /// 任务是否有推进 — 自上次循环检测以来 TODO 完成数是否增加
    /// </summary>
    public bool HasTaskProgressed { get; set; }

    // === 计时 ===

    /// <summary>
    /// 对话管道计时数据 — 追踪每轮各阶段耗时
    /// </summary>
    public ChatTiming Timing { get; } = new();

    // === 共享 ===

    /// <summary>
    /// 工具执行上下文 — 维护技能执行时的会话级状态
    /// 由 ChatService 传入共享实例，确保管道各阶段和 ChatService 使用同一状态
    /// </summary>
    public required ToolUseContext ToolUseContext { get; init; }
}