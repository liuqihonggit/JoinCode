namespace JoinCode.Abstractions.LLM.Chat;

public enum ChatStreamEventType {
    [EnumValue("content")] Content,
    /// <summary>系统通知（宿主/中间件旁白，不属于助手回复正文）</summary>
    [EnumValue("systemNotice")] SystemNotice,
    [EnumValue("thinking")] Thinking,
    [EnumValue("toolCallStart")] ToolCallStart,
    [EnumValue("toolCallEnd")] ToolCallEnd,
    [EnumValue("toolProgress")] ToolProgress,
    [EnumValue("loopDetected")] LoopDetected,
    [EnumValue("timingSummary")] TimingSummary,
    [EnumValue("complete")] Complete,
    [EnumValue("tombstone")] Tombstone,
    [EnumValue("agentStarted")] AgentStarted,
    [EnumValue("agentFinished")] AgentFinished,
    /// <summary>轮内注入的输入已在步首进入上下文（宿主据此投影轮内 <c>user/message</c>）</summary>
    [EnumValue("steerInput")] SteerInput
}

public sealed class ChatStreamEvent {
    /// <summary>获取事件类型。</summary>
    public ChatStreamEventType Type { get; init; }
    /// <summary>获取文本内容。</summary>
    public string? Content { get; init; }
    /// <summary>获取思考内容。</summary>
    public string? ThinkingContent { get; init; }
    /// <summary>思考块是否被服务端脱敏（TASK069 #18 — Thinking 事件专用；true = 无 CoT 文本，
    /// UI 渲染 "✻ Thinking…" 存根而非空思考行）。</summary>
    public bool IsRedacted { get; init; }
    /// <summary>获取工具名称。</summary>
    public string? ToolName { get; init; }
    /// <summary>获取工具调用标识。</summary>
    public ToolCallId? ToolCallId { get; init; }
    /// <summary>获取工具调用参数。</summary>
    public string? ToolArguments { get; init; }
    /// <summary>获取工具结果文本。</summary>
    public string? ToolResultText { get; init; }
    /// <summary>获取是否为工具错误。</summary>
    public bool IsToolError { get; init; }
    /// <summary>
    /// 工具错误码 — <c>ToolErrorCode</c> 的字符串值（如 <c>PD002</c>）。
    /// 消费方按码判定失败原因（权限拒绝等），不得再用结果文本猜语义（TASK125）。
    /// 用字符串而非枚举：本层为更低层的 primitives，不能反向依赖 models 层枚举。
    /// </summary>
    /// <remarks>
    /// 生产方：<c>QueryStreamChunkAdapter</c> 取 <c>ToolResult.ErrorCode</c> 填这里，再经
    /// <c>AgentStreamChunkAdapter</c> / <c>SessionController</c> 透传到
    /// <c>IEventConsumer.OnToolEnd(..., errorCode)</c>。链上任一环丢掉这个值，消费方就只剩文本可猜，
    /// 所以每一跳都有测试锁（如 <c>SessionControllerTests.StreamResponseAsync_ToolEnd_ForwardsStructuredErrorCode</c>）。
    /// 加参数这类签名变更会打断全部手写实现（含测试 fake → CS0535），改前先数实现方。
    /// </remarks>
    public string? ToolErrorCode { get; init; }
    /// <summary>获取令牌使用情况。</summary>
    public TokenUsage? Usage { get; init; }
    /// <summary>获取模型标识。</summary>
    public string? ModelId { get; init; }

    /// <summary>获取查询终止原因（end_turn/max_tokens/content_filter/tool_calls/error_*），仅 Done 事件携带。</summary>
    public string? StopReason { get; init; }

    /// <summary>
    /// 结构化 Patch — 对齐 TS FileEditOutput.structuredPatch
    /// 仅 ToolCallEnd 事件携带，传递给 UI 渲染
    /// </summary>
    public StructuredPatchHunk[]? StructuredPatch { get; init; }

    /// <summary>
    /// 工具进度消息 — 对齐 TS WebSearchTool onProgress
    /// 仅 ToolProgress 事件携带，传递搜索进度给 TUI 层
    /// </summary>
    public string? ProgressMessage { get; init; }

    /// <summary>
    /// 进度类型标识 — 对齐 TS WebSearchProgress.type
    /// "query_update" 或 "search_results_received"
    /// </summary>
    public string? ProgressType { get; init; }

    /// <summary>
    /// 工具已用时间（毫秒）— 对齐 TS ToolProgressData.elapsedTimeMs / ShellTimeDisplay：
    /// 仅 ToolProgress 事件携带，Bash/PowerShell 执行进度由 ShellExecutionMiddleware 权威计算；
    /// 无 elapsed 的工具（web search 等）为 null。TASK069 #16。
    /// </summary>
    public long? ElapsedTimeMs { get; init; }

    /// <summary>
    /// 循环检测触发次数 — 仅 LoopDetected 事件携带
    /// </summary>
    public int LoopTriggerCount { get; init; }

    /// <summary>
    /// 循环起点索引 — 仅 LoopDetected 事件携带，用于截断
    /// </summary>
    public int LoopStartIndex { get; init; }

    /// <summary>
    /// 子代理 ID — 非 null 表示该事件是子代理内部活动（GUI 按此路由到 SubAgentRunTracker），
    /// 对齐 TS onProgress 附着 toolUseID 的模式；主对话事件此字段为 null
    /// </summary>
    public AgentId? AgentId { get; init; }

    /// <summary>子代理显示名（如 "explore"）— 仅 AgentStarted 事件携带</summary>
    public string? AgentName { get; init; }

    /// <summary>子代理任务描述 — 仅 AgentStarted 事件携带</summary>
    public string? AgentDescription { get; init; }

    /// <summary>子代理角色（researcher/coder/...）— 仅 AgentStarted 事件携带</summary>
    public string? AgentRole { get; init; }

    /// <summary>子代理是否成功 — 仅 AgentFinished 事件携带</summary>
    public bool? AgentSuccess { get; init; }

    /// <summary>子代理执行时长（毫秒）— 仅 AgentFinished 事件携带</summary>
    public long? AgentExecutionTimeMs { get; init; }

    /// <summary>是否为子代理活动事件（AgentId 非 null 即是，含 Started/Finished 与中间活动）</summary>
    public bool IsSubAgentActivity => AgentId is not null;

    /// <summary>创建文本内容事件。</summary>
    public static ChatStreamEvent Text(string content) => new() {
        Type = ChatStreamEventType.Content,
        Content = content
    };

    /// <summary>创建系统通知事件（旁白，不混入助手回复正文）。</summary>
    /// <param name="content">通知文本</param>
    public static ChatStreamEvent SystemNotice(string content) => new() {
        Type = ChatStreamEventType.SystemNotice,
        Content = content
    };

    /// <summary>创建思考内容事件。</summary>
    /// <param name="thinkingContent">思考文本（脱敏块为空串）</param>
    /// <param name="redacted">服务端脱敏标记（TASK069 #18 — true 时 UI 渲染 "✻ Thinking…" 存根）</param>
    public static ChatStreamEvent Thinking(string thinkingContent, bool redacted = false) => new() {
        Type = ChatStreamEventType.Thinking,
        ThinkingContent = thinkingContent,
        IsRedacted = redacted
    };

    /// <summary>创建工具调用开始事件。</summary>
    public static ChatStreamEvent ToolStart(string toolName, ToolCallId? toolCallId = null, string? arguments = null) => new() {
        Type = ChatStreamEventType.ToolCallStart,
        ToolName = toolName,
        ToolCallId = toolCallId,
        ToolArguments = arguments
    };

    /// <summary>创建工具调用结束事件。</summary>
    public static ChatStreamEvent ToolEnd(string toolName, string? resultText = null, ToolCallId? toolCallId = null, bool isError = false, StructuredPatchHunk[]? structuredPatch = null, string? toolErrorCode = null) => new() {
        Type = ChatStreamEventType.ToolCallEnd,
        ToolName = toolName,
        ToolCallId = toolCallId,
        ToolResultText = resultText,
        IsToolError = isError,
        StructuredPatch = structuredPatch,
        ToolErrorCode = toolErrorCode
    };

    /// <summary>
    /// 工具进度事件 — 对齐 TS WebSearchTool onProgress
    /// 传递搜索进度（query_update/search_results_received）给 TUI 层
    /// </summary>
    public static ChatStreamEvent ToolProgress(string toolName, string progressType, string progressMessage, ToolCallId? toolCallId = null, long? elapsedTimeMs = null) => new() {
        Type = ChatStreamEventType.ToolProgress,
        ToolName = toolName,
        ToolCallId = toolCallId,
        ProgressType = progressType,
        ProgressMessage = progressMessage,
        ElapsedTimeMs = elapsedTimeMs
    };

    /// <summary>创建循环检测事件。</summary>
    public static ChatStreamEvent LoopDetected(int triggerCount, int loopStartIndex, string? repeatedPattern = null) => new() {
        Type = ChatStreamEventType.LoopDetected,
        LoopTriggerCount = triggerCount,
        LoopStartIndex = loopStartIndex,
        Content = repeatedPattern
    };

    /// <summary>创建计时摘要事件。</summary>
    public static ChatStreamEvent TimingSummary(string summary) => new() {
        Type = ChatStreamEventType.TimingSummary,
        Content = summary
    };

    /// <summary>创建完成事件。</summary>
    public static ChatStreamEvent Done(TokenUsage? usage = null, string? modelId = null, string? stopReason = null) => new() {
        Type = ChatStreamEventType.Complete,
        Usage = usage,
        ModelId = modelId,
        StopReason = stopReason
    };

    /// <summary>
    /// 子代理启动事件 — 携带身份元数据（名称/描述/角色），GUI 据此创建运行卡片
    /// </summary>
    public static ChatStreamEvent AgentStarted(AgentId agentId, string? name = null, string? description = null, string? role = null) => new() {
        Type = ChatStreamEventType.AgentStarted,
        AgentId = agentId,
        AgentName = name,
        AgentDescription = description,
        AgentRole = role
    };

    /// <summary>
    /// 子代理结束事件 — 携带成功标记/执行时长/token 用量/最终输出，GUI 定格统计卡片
    /// </summary>
    public static ChatStreamEvent AgentFinished(
        AgentId agentId, bool success, long? executionTimeMs = null, TokenUsage? usage = null, string? finalOutput = null) => new() {
            Type = ChatStreamEventType.AgentFinished,
            AgentId = agentId,
            AgentSuccess = success,
            AgentExecutionTimeMs = executionTimeMs,
            Usage = usage,
            Content = finalOutput
        };

    /// <summary>创建轮内注入事件 — 注入文本已在该 step 开头写入上下文（宿主投影为轮内 user/message）。</summary>
    /// <param name="content">注入的用户输入文本</param>
    public static ChatStreamEvent SteerInput(string content) => new() {
        Type = ChatStreamEventType.SteerInput,
        Content = content
    };

    /// <summary>按事件类型匹配并返回结果。</summary>
    public T Match<T>(
        Func<string, T> onText,
        Func<string, T> onThinking,
        Func<string, ToolCallId?, string?, T> onToolStart,
        Func<string, string?, ToolCallId?, bool, StructuredPatchHunk[]?, T> onToolEnd,
        Func<string, string, string, T> onToolProgress,
        Func<int, int, string?, T> onLoopDetected,
        Func<string, T> onTimingSummary,
        Func<TokenUsage?, string?, T> onDone,
        Func<string, T>? onAgentStarted = null,
        Func<string, bool?, T>? onAgentFinished = null,
        Func<string, T>? onSteerInput = null,
        Func<string, T>? onSystemNotice = null) {
        return Type switch {
            ChatStreamEventType.Content => onText(Content ?? string.Empty),
            ChatStreamEventType.Thinking => onThinking(ThinkingContent ?? string.Empty),
            ChatStreamEventType.ToolCallStart => onToolStart(ToolName ?? string.Empty, ToolCallId, ToolArguments),
            ChatStreamEventType.ToolCallEnd => onToolEnd(ToolName ?? string.Empty, ToolResultText, ToolCallId, IsToolError, StructuredPatch),
            ChatStreamEventType.ToolProgress => onToolProgress(ToolName ?? string.Empty, ProgressType ?? "", ProgressMessage ?? ""),
            ChatStreamEventType.LoopDetected => onLoopDetected(LoopTriggerCount, LoopStartIndex, Content),
            ChatStreamEventType.TimingSummary => onTimingSummary(Content ?? ""),
            ChatStreamEventType.Complete => onDone(Usage, ModelId),
            ChatStreamEventType.AgentStarted => onAgentStarted is not null
                ? onAgentStarted(AgentId?.Value ?? string.Empty)
                : throw new InvalidOperationException($"AgentStarted 事件需要 {nameof(onAgentStarted)} 回调"),
            ChatStreamEventType.AgentFinished => onAgentFinished is not null
                ? onAgentFinished(AgentId?.Value ?? string.Empty, AgentSuccess)
                : throw new InvalidOperationException($"AgentFinished 事件需要 {nameof(onAgentFinished)} 回调"),
            ChatStreamEventType.SteerInput => onSteerInput is not null
                ? onSteerInput(Content ?? string.Empty)
                : throw new InvalidOperationException($"SteerInput 事件需要 {nameof(onSteerInput)} 回调"),
            ChatStreamEventType.SystemNotice => onSystemNotice is not null
                ? onSystemNotice(Content ?? string.Empty)
                : throw new InvalidOperationException($"SystemNotice 事件需要 {nameof(onSystemNotice)} 回调"),
            _ => throw new InvalidOperationException($"Unknown event type: {Type}")
        };
    }

    /// <summary>按事件类型执行对应回调。</summary>
    public void Switch(
        Action<string> onText,
        Action<string> onThinking,
        Action<string, ToolCallId?, string?> onToolStart,
        Action<string, string?, ToolCallId?, bool, StructuredPatchHunk[]?> onToolEnd,
        Action<string, string, string> onToolProgress,
        Action<int, int, string?> onLoopDetected,
        Action<string> onTimingSummary,
        Action<TokenUsage?, string?> onDone,
        Action<string>? onAgentStarted = null,
        Action<string, bool?>? onAgentFinished = null,
        Action<string>? onSteerInput = null,
        Action<string>? onSystemNotice = null) {
        switch (Type) {
            case ChatStreamEventType.Content:
            onText(Content ?? string.Empty);
            break;
            case ChatStreamEventType.Thinking:
            onThinking(ThinkingContent ?? string.Empty);
            break;
            case ChatStreamEventType.ToolCallStart:
            onToolStart(ToolName ?? string.Empty, ToolCallId, ToolArguments);
            break;
            case ChatStreamEventType.ToolCallEnd:
            onToolEnd(ToolName ?? string.Empty, ToolResultText, ToolCallId, IsToolError, StructuredPatch);
            break;
            case ChatStreamEventType.ToolProgress:
            onToolProgress(ToolName ?? string.Empty, ProgressType ?? "", ProgressMessage ?? "");
            break;
            case ChatStreamEventType.LoopDetected:
            onLoopDetected(LoopTriggerCount, LoopStartIndex, Content);
            break;
            case ChatStreamEventType.TimingSummary:
            onTimingSummary(Content ?? "");
            break;
            case ChatStreamEventType.Complete:
            onDone(Usage, ModelId);
            break;
            // Agent 事件在未提供回调时静默忽略 — 保证既有消费方（AskClarifyCommand/SessionController）零改动兼容
            case ChatStreamEventType.AgentStarted:
            onAgentStarted?.Invoke(AgentId?.Value ?? string.Empty);
            break;
            case ChatStreamEventType.AgentFinished:
            onAgentFinished?.Invoke(AgentId?.Value ?? string.Empty, AgentSuccess);
            break;
            // 轮内注入在未提供回调时静默忽略 — 既有 CLI 消费方（未启用 steer）零改动
            case ChatStreamEventType.SteerInput:
            onSteerInput?.Invoke(Content ?? string.Empty);
            break;
            // 系统通知在未提供回调时静默忽略 — 旁白不进正文，既有消费方（SessionController/AskClarifyCommand）
            // 零改动兼容（TASK078 — 此前落 default 抛 Unknown event type 打死整个回合）
            case ChatStreamEventType.SystemNotice:
            onSystemNotice?.Invoke(Content ?? string.Empty);
            break;
            default:
            throw new InvalidOperationException($"Unknown event type: {Type}");
        }
    }
}