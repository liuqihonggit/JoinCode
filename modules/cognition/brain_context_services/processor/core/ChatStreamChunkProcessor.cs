namespace Core.Context;

/// <summary>
/// 流式块处理动作
/// </summary>
public enum ChunkAction {
    /// <summary>跳过当前块，继续处理下一个</summary>
    [EnumValue("continue")] Continue,
    /// <summary>发射事件并继续</summary>
    [EnumValue("yield")] Yield,
    /// <summary>发射事件并跳出循环（工具调用或循环输出检测）</summary>
    [EnumValue("break")] Break,
    /// <summary>检测到工具调用但继续流式（用于 StreamingToolExecutor 模式）</summary>
    [EnumValue("tool_use_detected")] ToolUseDetected
}

/// <summary>
/// 一轮迭代的累积状态
/// </summary>
public sealed partial class IterationState {
    /// <summary>链路调用 ID — 格式: {sessionId短码}.{序号}，由 LLMInvocationHandler 入口设置</summary>
    public string? CallId { get; set; }
    /// <summary>累积的助手文本响应</summary>
    public StringBuilder FullResponse { get; } = new();
    /// <summary>累积的思考内容</summary>
    public StringBuilder ThinkingResponse { get; } = new();
    /// <summary>流式响应中的 Token 用量</summary>
    public TokenUsage? StreamUsage { get; set; }
    /// <summary>流式响应中的模型 ID</summary>
    public string? StreamModelId { get; set; }
    /// <summary>检测到的工具调用名称</summary>
    public string? ToolCallName { get; set; }
    /// <summary>工具调用 ID</summary>
    public ToolCallId? ToolCallId { get; set; }
    /// <summary>工具调用参数（已解析）</summary>
    public Dictionary<string, JsonElement> ToolCallArguments { get; set; } = [];
    /// <summary>
    /// 本轮检测到的全部工具调用列表（支持单响应多工具调用）
    /// 对齐 TS: 同一 LLM 响应中的多个 tool_calls 按顺序执行
    /// </summary>
    public List<ToolCallEntry> ToolCalls { get; } = new();
    /// <summary>是否检测到工具调用</summary>
    public bool IsToolCallDetected => ToolCallName is not null;
    /// <summary>
    /// 本轮 LLM 输出包含可疑 XML 工具调用标签但无法完整解析。
    /// 用于 InvokeAsync while 循环检测后注入提示词让 LLM 重新生成。
    /// </summary>
    public bool SuspiciousTagsDetected { get; set; }
}

/// <summary>
/// 流式块处理结果
/// </summary>
public sealed record StreamChunkResult {
    /// <summary>
    /// 处理动作
    /// </summary>
    public required ChunkAction Action { get; init; }

    /// <summary>
    /// 要发射的事件列表
    /// </summary>
    public required IReadOnlyList<ChatStreamEvent> Events { get; init; }
}

/// <summary>
/// 聊天流式块处理器 — 解析 LLM 流式响应块并生成事件
/// 负责元数据解析、思考/内容分离、循环检测、用量提取
/// </summary>
public sealed partial class ChatStreamChunkProcessor : ServiceEntity, IChatStreamChunkProcessor {
    private readonly IOutputLoopDetector _loopDetector;
    private readonly IChatUsageProcessor _usageProcessor;
    private readonly ILogger<ChatStreamChunkProcessor>? _logger;

    /// <summary>
    /// 初始化流式块处理器
    /// </summary>
    public ChatStreamChunkProcessor(
        IOutputLoopDetector loopDetector,
        IChatUsageProcessor usageProcessor,
        ILogger<ChatStreamChunkProcessor>? logger = null) {
        _loopDetector = loopDetector;
        _usageProcessor = usageProcessor;
        _logger = logger;
    }

    /// <summary>
    /// 创建一轮迭代的状态 — 每轮工具调用前调用
    /// </summary>
    public IterationState CreateIterationState() => new();

    /// <summary>
    /// 处理单个流式块
    /// </summary>
    /// <param name="chunk">流式事件</param>
    /// <param name="state">迭代状态</param>
    /// <param name="streamingToolExecution">是否启用流式工具执行模式 — true 时检测到工具调用不 Break，继续流式</param>
    public StreamChunkResult ProcessChunk(StreamEvent chunk, IterationState state, bool streamingToolExecution = false) {
        if (TryHandleToolCalls(chunk, state, streamingToolExecution, out var toolResult)) return toolResult;
        if (TryHandleToolProgress(chunk, out var progressResult)) return progressResult;
        var isThinking = chunk.Metadata?.ContainsKey("thinking_content") == true
            || chunk.Metadata?.ContainsKey("reasoning_content") == true;
        if (chunk.Metadata?.ContainsKey("thinking_redacted") == true) {
            return new StreamChunkResult {
                Action = ChunkAction.Continue,
                Events = [ChatStreamEvent.Thinking(string.Empty, redacted: true)]
            };
        }
        var events = BuildContentEvents(chunk, state, isThinking);
        return FinalizeChunkResult(chunk, state, events);
    }

    private bool TryHandleToolCalls(StreamEvent chunk, IterationState state, bool streamingToolExecution, out StreamChunkResult result) {
        result = new StreamChunkResult { Action = ChunkAction.Continue, Events = [] };
        if (chunk.Metadata?.TryGetValue("AllToolCalls", out var allEl) != true
            || allEl.ValueKind != JsonValueKind.Array
            || allEl.GetArrayLength() == 0) return false;
        ParseAllToolCalls(allEl, state, _logger);
        if (state.ToolCalls.Count == 0) {
            _logger?.LogWarning("AllToolCalls 数组非空但全部 Name 为空，跳过");
            return true;
        }
        var first = state.ToolCalls[0];
        state.ToolCallName = first.Name;
        state.ToolCallId = ToolCallId.From(first.Id);
        state.ToolCallArguments = JsonArgumentParser.Parse(first.Arguments);
        result = new StreamChunkResult { Action = streamingToolExecution ? ChunkAction.ToolUseDetected : ChunkAction.Break, Events = [] };
        return true;
    }

    private static bool TryHandleToolProgress(StreamEvent chunk, out StreamChunkResult result) {
        result = new StreamChunkResult { Action = ChunkAction.Continue, Events = [] };
        if (chunk.Metadata?.TryGetValue("server_tool_use", out var stuEl) == true && stuEl.ValueKind == JsonValueKind.True) {
            var toolName = chunk.Metadata?.TryGetValue("tool_name", out var tnEl) == true && tnEl.ValueKind == JsonValueKind.String
                ? tnEl.GetString() ?? "web_search" : "web_search";
            var toolUseId = chunk.Metadata?.TryGetValue("tool_use_id", out var tuiEl) == true && tuiEl.ValueKind == JsonValueKind.String
                ? tuiEl.GetString() : null;
            if (chunk.Metadata?.TryGetValue("query_update", out var quEl) == true && quEl.ValueKind == JsonValueKind.String) {
                result = new StreamChunkResult { Action = ChunkAction.Continue, Events = [ChatStreamEvent.ToolProgress(toolName, "query_update", quEl.GetString() ?? "", toolUseId is null ? null : ToolCallId.From(toolUseId))] };
                return true;
            }
            result = new StreamChunkResult { Action = ChunkAction.Continue, Events = [ChatStreamEvent.ToolProgress(toolName, "server_tool_use", "Searching…", toolUseId is null ? null : ToolCallId.From(toolUseId))] };
            return true;
        }
        if (chunk.Metadata?.TryGetValue("web_search_result", out var wsrEl) != true || wsrEl.ValueKind != JsonValueKind.True) return false;
        var toolUseId2 = chunk.Metadata?.TryGetValue("tool_use_id", out var tuiEl2) == true && tuiEl2.ValueKind == JsonValueKind.String
            ? tuiEl2.GetString() : null;
        if (chunk.Metadata?.TryGetValue("search_links", out var slEl) == true && slEl.ValueKind == JsonValueKind.String) {
            var links = slEl.GetString() ?? "";
            result = new StreamChunkResult { Action = ChunkAction.Continue, Events = [ChatStreamEvent.ToolProgress("web_search", "search_results_received", $"Found {links.Count(c => c == '\n')} results", toolUseId2 is null ? null : ToolCallId.From(toolUseId2))] };
            return true;
        }
        if (chunk.Metadata?.TryGetValue("search_error", out var seEl) == true && seEl.ValueKind == JsonValueKind.String) {
            result = new StreamChunkResult { Action = ChunkAction.Continue, Events = [ChatStreamEvent.ToolProgress("web_search", "search_results_received", $"Search error: {seEl.GetString() ?? "unknown"}", toolUseId2 is null ? null : ToolCallId.From(toolUseId2))] };
            return true;
        }
        result = new StreamChunkResult { Action = ChunkAction.Continue, Events = [] };
        return true;
    }

    private ChatStreamEvent[] BuildContentEvents(StreamEvent chunk, IterationState state, bool isThinking) {
        // 无内容（null 或空串）不发事件：空串 delta 会产生 Text("")/Thinking("") 噪音事件。
        // 与 LoopInterventionMiddleware 的 !string.IsNullOrEmpty 守卫保持一致。
        if (string.IsNullOrEmpty(chunk.Content)) return [];
        if (isThinking) {
            state.ThinkingResponse.Append(chunk.Content);
            return [ChatStreamEvent.Thinking(chunk.Content)];
        }
        state.FullResponse.Append(chunk.Content);
        var loopResult = _loopDetector.Detect(state.FullResponse);
        if (!loopResult.IsLoopDetected) return [ChatStreamEvent.Text(chunk.Content)];
        _logger?.LogWarning("[ChatStreamChunkProcessor] 检测到LLM循环输出，第{N}次触发，重复模式长度: {Len}, 重复次数: {Count}",
            loopResult.LoopTriggerCount, loopResult.RepeatedPattern?.Length ?? 0, loopResult.RepeatCount);
        return [
            ChatStreamEvent.Text(chunk.Content),
            ChatStreamEvent.LoopDetected(loopResult.LoopTriggerCount, loopResult.LoopStartIndex, loopResult.RepeatedPattern)
        ];
    }

    private StreamChunkResult FinalizeChunkResult(StreamEvent chunk, IterationState state, ChatStreamEvent[] events) {
        if (chunk.Metadata?.TryGetValue("Usage", out var usageEl) == true && usageEl.ValueKind == JsonValueKind.Object) {
            try {
                state.StreamUsage = JsonSerializer.Deserialize<TokenUsage>(usageEl, ChatServiceJsonContext.Default.TokenUsage);
            } catch (Exception ex) when (ex is JsonException or FormatException) {
                _logger?.LogWarning(ex, "TokenUsage 反序列化失败，跳过 Usage 数据");
            }
        }
        if (chunk.Metadata is not null) _usageProcessor.TryExtractRateLimitData(chunk.Metadata);
        if (chunk.ModelId is not null) state.StreamModelId = chunk.ModelId;
        return new StreamChunkResult {
            Action = events.Length > 0 ? ChunkAction.Yield : ChunkAction.Continue,
            Events = events
        };
    }

    /// <summary>
    /// 解析 AllToolCalls 元数据为 ToolCallEntry 列表
    /// 格式: [{"Id":"...","Name":"...","Arguments":"..."},...]
    /// 对每个工具调用独立执行参数修复（RepairToolName + RepairJson）
    /// </summary>
    private static void ParseAllToolCalls(JsonElement allEl, IterationState state, ILogger<ChatStreamChunkProcessor>? logger = null) {
        foreach (var item in allEl.EnumerateArray()) {
            string? id = null;
            string? name = null;
            var arguments = "{}";

            if (item.TryGetProperty("Id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                id = idProp.GetString();
            if (item.TryGetProperty("Name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                name = nameProp.GetString();
            if (item.TryGetProperty("Arguments", out var argsProp) && argsProp.ValueKind == JsonValueKind.String)
                arguments = argsProp.GetString() ?? "{}";

            if (string.IsNullOrWhiteSpace(name)) continue;

            state.ToolCalls.Add(ToolCallRepairHelper.Repair(new ToolCallEntry {
                Id = id,
                Name = name,
                Arguments = arguments
            }, logger));
        }
    }
}
