namespace NativeTui.Host;

/// <summary>
/// 进程内事件直连消费器 — IEventConsumer 的 native_tui 宿主实现（第四实现：CLI DX / GUI / bridge / 进程内直连），
/// ADR 0143 阶段二零协议税核心：引擎回调实时构造内存 BridgeEvent record 推入并发队列
/// （Actor 邮箱模型：回合线程生产，主循环 tick 排空消费，无共享锁，对齐 Core BridgeEventPump 的 ConcurrentQueue 先例），
/// 不经 JSON 序列化。语义与 engine BridgeEventConsumer 完全对齐（唯一差异：WriteEvent 序列化 stdout → 队列写内存对象）：
/// OnText → token_delta；OnThinking 回合内单次信号 + 墙钟差结算 thinking_ended；
/// OnToolStart/OnToolEnd → tool_call/tool_result（摘要截断 200 + error 前缀 + StructuredPatch → DiffHunk 投影 +

/// 原始输出预截断投影 raw_output/hidden_lines）；OnToolProgress → tool_progress(TASK065 P3 —
/// Bash 执行中输出快照流式上屏)；OnDone → assistant_message(完整文本) + token_usage(用量汇总)；
/// OnBackgroundTask → background_task(M8-8 常驻面板 upsert)。/// OnLoopDetected/OnTimingSummary 不消费。
/// </summary>
public sealed class InProcessEventConsumer : IResettableEventConsumer {
    /// <summary>工具结果摘要截断上限（对齐 engine BridgeEventConsumer 的 200 字符显示截断）。</summary>
    private static readonly int ToolResultSummaryLimit = FeatureFlagCatalog.GetInt("InProcessEventConsumer.ToolResultSummaryLimit"); // yaml默认 200

    /// <summary>工具结果原始输出预览行数上限（对齐基准 terminal.ts MAX_LINES_TO_SHOW=3 — 超出折叠）。</summary>
    private static readonly int ToolResultPreviewLines = FeatureFlagCatalog.GetInt("InProcessEventConsumer.ToolResultPreviewLines"); // yaml默认 3

    /// <summary>工具结果原始输出存储上限（字符）— 点击原地展开必须能看全常见输出；
    /// 旧值 960（= 基准 renderTruncatedContent 的 3 行渲染前缀预算）把数据本身截掉，
    /// 展开零新增行 = 数据丢失。64K 覆盖常见 read/grep 输出，同时防 64MB dump 撑爆内存事件链与渲染管线；
    /// 与 engine BridgeEventConsumer 常量镜像。</summary>
    private static readonly int ToolResultRawOutputLimit = FeatureFlagCatalog.GetInt("InProcessEventConsumer.ToolResultRawOutputLimit"); // yaml默认 64 * 1024

    /// <summary>预截断注记 — 追加在截断内容尾部（折叠态只显示前 3 行不可见；展开末行诚实告知缺失）。</summary>
    private const string ToolResultTruncationNote = "… (输出超出 64K 字符上限，已截断)";

    private readonly ConcurrentQueue<BridgeEvent> _events;
    private readonly Func<long> _wallClock;
    private readonly QueryId? _queryId;
    private readonly MessageIdSequence _messageIds;
    private readonly StringBuilder _fullResponse = new();
    private readonly StringBuilder _thinkingContent = new();
    private long? _thinkingStartMs;
    private bool _thinkingSignalled;
    private int _thinkingTotalMs;

    /// <summary>本回合思考块被服务端脱敏（TASK069 #18 — 无 CoT 文本，OnDone 带标记供 UI 渲染存根）。</summary>
    private bool _thinkingRedacted;

    /// <summary>命令回合纯文本模式（TASK065 F6 — DispatchSlashCommandAsync 置位：OnDone 跳过
    /// Markdig 投影发 Markdown:null，防 /help 类缩进对齐文本被解释为代码块/框线表格错位；
    /// OnDone 后自动复位，Reset 兜底复位 — 对话回合 Markdown 投影不受影响）。</summary>
    private bool _commandPlainTextMode;

    /// <summary>构造函数 — 自建队列（独立使用场景）；注入墙钟、queryId（ADR 0165）与会话级消息序号。</summary>
    public InProcessEventConsumer(Func<long>? wallClock = null, QueryId? queryId = null, MessageIdSequence? messageIds = null)
        : this([], wallClock, queryId, messageIds) {
    }

    /// <summary>构造函数 — 注入共享队列（EngineTurnClient 场景：生命周期与回合内部事件同队 FIFO 保序）；
    /// queryId 非空时所有查询事件自动归因（background_task 例外，自带 TaskId）；
    /// messageIds 由宿主共享 — 每查询独立 consumer 时消息序号仍需会话级递增（ADR 0165）。</summary>
    public InProcessEventConsumer(ConcurrentQueue<BridgeEvent> events, Func<long>? wallClock = null,
        QueryId? queryId = null, MessageIdSequence? messageIds = null) {
        _events = events;
        _wallClock = wallClock ?? (static () => Environment.TickCount64);
        _queryId = queryId;
        _messageIds = messageIds ?? new MessageIdSequence();
    }

    /// <summary>重置回合内状态（新一轮对话前由宿主调用，防跨回合泄漏；队列不清 — 回合边界由生命周期事件标记）。
    /// 消息序号不重置（跨回合递增 — 会话级 MessageId）；命令纯文本模式兜底复位（异常中断的命令回合）。</summary>
    public void Reset() {
        _fullResponse.Clear();
        _thinkingContent.Clear();
        _thinkingStartMs = null;
        _thinkingSignalled = false;
        _thinkingTotalMs = 0;
        _thinkingRedacted = false;
        _commandPlainTextMode = false;
    }

    /// <summary>进入命令回合纯文本模式（internal — DispatchSlashCommandAsync 命令回合开头置位；
    /// OnDone 发纯文本 AssistantMessage 后自动复位）。</summary>
    internal void BeginCommandTurn() => _commandPlainTextMode = true;

    /// <summary>收到文本内容 → token_delta(length, text)（M8-1 逐字流式 — 携带增量文本供 StreamingTextItem 原地追加）；思考结束时结算 thinking_ended。</summary>
    public void OnText(string content) {
        EndThinkingIfActive();
        if (content.Length == 0)
            return;
        _fullResponse.Append(content);
        WriteEvent(new BridgeEvent.TokenDelta(content.Length, content));
    }

    /// <summary>收到思考内容 — 回合内首个思考发 thinking_started（回合内单次信号，Reset 后新回合再发）；
    /// 多段思考（think→text→think）每段重启计时（时长累计语义）；内容全量累积（TASK062 CoT）。</summary>
    public void OnThinking(string thinking) {
        if (thinking.Length > 0) {
            if (!_thinkingSignalled) {
                _thinkingSignalled = true;
                WriteEvent(new BridgeEvent.ThinkingStarted());
            }

            if (_thinkingStartMs is null) {
                _thinkingStartMs = _wallClock();
            }

            _thinkingContent.Append(thinking);
        }
    }

    /// <summary>TASK069 #18 — 思考块被服务端脱敏：无 CoT 文本可累积，仅标记本回合存在脱敏思考
    /// （OnDone 经 AssistantMessage.ThinkingRedacted 告知 UI 渲染 "✻ Thinking…" 存根）；同时按思考
    /// 起始语义发 thinking_started（spinner 进入 Thinking 模式，与正常思考一致）。</summary>
    public void OnThinkingRedacted() {
        _thinkingRedacted = true;
        if (!_thinkingSignalled) {
            _thinkingSignalled = true;
            WriteEvent(new BridgeEvent.ThinkingStarted());
        }

        _thinkingStartMs ??= _wallClock();
    }

    /// <summary>工具调用开始 → tool_call(name, args)；思考结束时结算 thinking_ended。</summary>
    public void OnToolStart(string toolName, ToolCallId? toolCallId, string? arguments) {        EndThinkingIfActive();
        WriteEvent(new BridgeEvent.ToolCall(toolName, arguments ?? string.Empty));
    }

    /// <summary>工具调用结束 → tool_result(截断摘要 + 结构化 isError + 结构化补丁投影 + 原始输出预截断投影)。
    /// TASK069-M2/M5 — isError 结构化下发（此前只折成摘要文本前缀，TUI 拿不到权威标记）。</summary>
    public void OnToolEnd(string toolName, string? resultText, ToolCallId? toolCallId, bool isError, StructuredPatchHunk[]? patch, string? errorCode = null) {
        var (rawOutput, hiddenLines) = ProjectRawOutput(resultText);
        WriteEvent(new BridgeEvent.ToolResult(BuildSummary(resultText), ProjectPatch(patch), rawOutput, hiddenLines, isError));
    }

    /// <summary>工具调用进度 → ToolProgress（TASK065 P3 — Bash/PowerShell 执行中输出快照流式上屏；
    /// progressType 透传引擎侧既有类型，null message 空串投影 — 对齐 bridge 形态逐行为镜像）。</summary>
    public void OnToolProgress(string toolName, string progressType, string? progressMessage, long? elapsedTimeMs = null) {
        WriteEvent(new BridgeEvent.ToolProgress(toolName, progressType, progressMessage ?? string.Empty, elapsedTimeMs));
    }

    /// <summary>检测到循环输出 — TUI 不消费，忽略（对齐 bridge 形态）。</summary>
    public void OnLoopDetected(int triggerCount, int loopStartIndex, string? repeatedPattern) {
    }

    /// <summary>计时摘要 — TUI 不消费，忽略（对齐 bridge 形态）。</summary>
    public void OnTimingSummary(string summary) {
    }

    /// <summary>流式响应完成 → 思考结算 + assistant_message(完整文本 + Markdown 投影；无语法快路径降级纯文本
    /// ；命令回合纯文本模式强制 Markdown=null — TASK065 F6 防缩进对齐文本被 Markdig 重排，发后自动复位)
    /// + token_usage(用量汇总 — usage null 不发；与 engine BridgeEventConsumer 行序镜像：assistant 前、收尾发)。</summary>
    public void OnDone(TokenUsage? usage, string? modelId, string? stopReason = null) {
        EndThinkingIfActive();
        if (_fullResponse.Length > 0) {
            var fullText = _fullResponse.ToString();
            // TASK062 结构化组装 — MessageId 会话级递增（Ctrl+O 定位/transcript 对账）+
            // 思考总时长（多段累计）+ CoT 全文（Ctrl+O 展开渲染；空 → null 不输出字段）
            var thinking = _thinkingContent.ToString();
            WriteEvent(new BridgeEvent.AssistantMessage(
                fullText,
                _commandPlainTextMode ? null : MarkdigProjector.ProjectOptional(fullText),
                MessageId: _messageIds.Next(),
                ThinkingDurationMs: _thinkingTotalMs,
                ThinkingContent: thinking.Length > 0 ? thinking : null,
                ThinkingRedacted: _thinkingRedacted));
            _thinkingRedacted = false;
            _commandPlainTextMode = false;
        }

        EnqueueTokenUsageIfAvailable(usage);
    }

    /// <summary>子代理启动 → SubagentStarted（DSG041 批4 — 显式实现：DIM 默认实现经类类型调用不可见；
    /// ReplBridgeDriver 路由已就绪，分组渲染零改动验收面）。</summary>
    public void OnSubagentStarted(AgentCoreIdentity agent, string description) {
        WriteEvent(new BridgeEvent.SubagentStarted(agent.AgentId.Value, agent.DisplayName ?? string.Empty, description));
    }

    /// <summary>子代理工具活动 → SubagentToolUse（原地更新组条目 + 活动日志环形缓冲）。</summary>
    public void OnSubagentToolUse(AgentId subagentId, string toolName, string summary, int tokenGain) {
        WriteEvent(new BridgeEvent.SubagentToolUse(subagentId.Value, toolName, summary, tokenGain));
    }

    /// <summary>子代理完成 → SubagentFinished（条目定格，isError 聚合组头 ● 红；tokenTotal 完成态权威校正）。</summary>
    public void OnSubagentFinished(AgentId subagentId, bool isError, int tokenTotal, TokenUsage? usage = null) {
        WriteEvent(new BridgeEvent.SubagentFinished(subagentId.Value, isError, tokenTotal));
    }

    /// <summary>上下文余量 → ContextUsage（M8-7 TASK064 P1 — 引擎回调三参直传内存事件；
    /// percentLeft 引擎侧算好，ReplBridgeDriver 路由 footer 告警。接口同步由引擎侧 IEventConsumer DIM 完成）。</summary>
    public void OnContextUsage(int promptTokens, int contextWindowTokens, int percentLeft) {
        WriteEvent(new BridgeEvent.ContextUsage(promptTokens, contextWindowTokens, percentLeft));
    }

    /// <summary>后台任务状态更新 → BackgroundTask（M8-8 — 四参直传内存事件；(kind,taskId) upsert 常驻面板条目，
    /// 终态驻留。显式实现：DIM 默认实现经类类型调用不可见，缺显式实现时泵经 IEventConsumer 调用会静默落入接口空实现）。</summary>
    public void OnBackgroundTask(string kind, TaskId taskId, string description, string state, string? detail = null) {
        // 会话级 upsert 事件以自身 TaskId 归因，不打查询 queryId（ADR 0165）
        _events.Enqueue(new BridgeEvent.BackgroundTask(kind, taskId.Value, description, state, detail));
    }

    /// <summary>蜂群编队快照 → SwarmUpdated（按 SwarmId 原地 upsert 到 SwarmGroupItem，含 DAG 深度与最近活动）。</summary>
    public void OnSwarmUpdated(SwarmId swarmId, string formation, IReadOnlyList<SwarmNodeSummary> nodes, int elapsedMs = 0) {
        var projected = new List<SwarmNodeSnapshot>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++) {
            var n = nodes[i];
            projected.Add(new SwarmNodeSnapshot(
                NodeId: n.NodeId.Value,
                Role: n.Role,
                Goal: n.Goal,
                State: n.State,
                Depth: n.Depth,
                DependsOn: n.DependsOn,
                ToolUses: n.ToolUses,
                Tokens: n.Tokens,
                LastActivity: n.LastActivity,
                IsError: n.IsError));
        }

        _events.Enqueue(new BridgeEvent.SwarmUpdated(swarmId.Value, formation, projected, elapsedMs));
    }

    /// <summary>上下文压缩完成 → CompactCompleted（TASK070 C6/DSG046 — 四参直传内存事件；
    /// ReplBridgeDriver 路由 TokenUsageTracker.Reset + 通知上屏。显式实现：DIM 默认实现经类类型调用不可见 — 先例同上）。</summary>
    public void OnCompactCompleted(int messagesSummarized, long originalTokens, long compressedTokens, bool isAuto) {
        WriteEvent(new BridgeEvent.CompactCompleted(messagesSummarized, originalTokens, compressedTokens, isAuto));
    }

    /// <summary>引擎阶段状态 → StatusChanged（"compacting" = 上下文压缩进行中，null = 阶段结束；
    /// ReplBridgeDriver 路由 spinner 行提示。显式实现：DIM 默认实现经类类型调用不可见 — 先例同上）。</summary>
    public void OnStatus(string? status, string? permissionMode = null) {
        WriteEvent(new BridgeEvent.StatusChanged(status));
    }

    /// <summary>速率限制快照 → RateLimit（IRateLimitTracker 更新；显式实现：DIM 默认实现经类类型调用不可见）。</summary>
    public void OnRateLimit(string status, long? resetsAt, string? rateLimitType) {
        WriteEvent(new BridgeEvent.RateLimit(status, resetsAt, rateLimitType));
    }

    /// <summary>Hook 开始执行 → HookStarted（IHookOrchestrator HookStartedEvent）。</summary>
    public void OnHookStarted(HookId hookId, string hookName, string hookEvent) {
        WriteEvent(new BridgeEvent.HookStarted(hookId.Value, hookName, hookEvent));
    }

    /// <summary>Hook 执行中输出 → HookProgress（HookProgressEvent stdout/stderr 片段）。</summary>
    public void OnHookProgress(HookId hookId, string hookName, string hookEvent, string? stdout, string? stderr) {
        WriteEvent(new BridgeEvent.HookProgress(hookId.Value, hookName, hookEvent, stdout, stderr));
    }

    /// <summary>Hook 执行结束 → HookResponse（HookResponseEvent — output/stdout/stderr/exitCode/outcome 原样透传）。</summary>
    public void OnHookResponse(HookId hookId, string hookName, string hookEvent, string? output, string? stdout, string? stderr, int? exitCode, string outcome) {
        WriteEvent(new BridgeEvent.HookResponse(hookId.Value, hookName, hookEvent, output, stdout, stderr, exitCode, outcome));
    }

    /// <summary>会话累计费用 → SessionCost（ICostTracker 权威值 — 每回合记账后上报；
    /// ReplBridgeDriver 路由 FooterState.SessionCostUsd。显式实现：DIM 默认实现经类类型调用不可见 — 先例同上）。</summary>
    public void OnSessionCost(decimal costUsd) {
        WriteEvent(new BridgeEvent.SessionCost(costUsd));
    }

    /// <summary>自动重试通知 → Retry（TASK070 E2/DSG046 — 四参直传内存事件，ReplBridgeDriver 路由 spinner 行提示；
    /// 显式实现：DIM 默认实现经类类型调用不可见 — 先例同上）。</summary>
    public void OnRetry(string reason, int attempt, int maxRetries, int delayMs) {
        WriteEvent(new BridgeEvent.Retry(reason, attempt, maxRetries, delayMs));
    }

    /// <summary>系统旁白 → SystemNotice（TASK130-A5 — hook systemMessage 上屏；ReplBridgeDriver 落 dim 行，
    /// 不进对话正文。显式实现：DIM 默认实现经类类型调用不可见 — 先例同上）。</summary>
    public void OnSystemNotice(string message) {
        if (!string.IsNullOrEmpty(message)) {
            WriteEvent(new BridgeEvent.SystemNotice(message));
        }
    }

    /// <summary>认证结算 → AuthStatusChanged（TASK188 — /login 等认证命令结束时由 LoginCommand 上报；
    /// 会话级事件不带 queryId：宿主据此重拉 Hub 模型并刷新 session_info，否则登录后必须重启才生效）。</summary>
    public void OnAuthStatus(bool isAuthenticating, List<string>? output = null, string? error = null) {
        if (isAuthenticating) return;
        _events.Enqueue(new BridgeEvent.AuthStatusChanged(string.IsNullOrEmpty(error), error));
    }

    /// <summary>每轮提示词注入快照 → PromptInjected（TASK145 — 预处理后本轮真实系统提示词全文；
    /// ReplBridgeDriver 建对应轮次的 PromptContextItem。显式实现：DIM 默认实现经类类型调用不可见 — 先例同上）。</summary>
    public void OnPromptInjected(PromptInjectionSnapshot snapshot) {
        if (!string.IsNullOrEmpty(snapshot.SystemPrompt)) {
            WriteEvent(new BridgeEvent.PromptInjected(snapshot.SystemPrompt, snapshot.ToolInventory, snapshot.ToolCount));
        }
    }

    /// <summary>排空事件队列 — 主循环每 tick 调用，取走全部待处理事件（ConcurrentQueue 多生产单消费安全）。</summary>
    public IReadOnlyList<BridgeEvent> DrainEvents() {
        List<BridgeEvent>? drained = null;
        while (_events.TryDequeue(out var bridgeEvent))
            (drained ??= []).Add(bridgeEvent);
        return (IReadOnlyList<BridgeEvent>?)drained ?? [];
    }

    /// <summary>写入一条查询事件 — 自动打当前 queryId（ADR 0165）；无界队列入队不阻塞。</summary>
    private void WriteEvent(BridgeEvent bridgeEvent) {
        if (_queryId is { IsEmpty: false })
            bridgeEvent = bridgeEvent with { QueryId = _queryId };
        _events.Enqueue(bridgeEvent);
    }

    /// <summary>回合用量汇总 → TokenUsage 事件（OnDone 收尾发射；usage null 不发 — 无数据不噪音；
    /// ContextTokens/ContextLimitTokens 引擎暂无 context window 数据源，null 通道留待接线）。</summary>
    private void EnqueueTokenUsageIfAvailable(TokenUsage? usage) {
        if (usage is null) {
            return;
        }

        WriteEvent(new BridgeEvent.TokenUsage(usage.PromptTokens, usage.CompletionTokens));
    }

    /// <summary>思考结束结算（进入产出或回合结束时调用，幂等）— 段时长累计入回合思考总时长（TASK062）。</summary>
    private void EndThinkingIfActive() {
        if (_thinkingStartMs is not long start)
            return;
        _thinkingStartMs = null;
        var duration = Math.Max(0, _wallClock() - start);
        _thinkingTotalMs += (int)Math.Min(int.MaxValue, duration);
        Diag.WriteLine($"[THINK] 思考段结算 duration={duration}ms chars={_thinkingContent.Length}");
        WriteEvent(new BridgeEvent.ThinkingEnded(duration));
    }

    /// <summary>工具结果摘要：纯内容截断（TASK069-M5 — 错误标记改由 `isError` 结构化字段承载；
    /// 与 engine BridgeEventConsumer.BuildSummary 逐行为镜像）。</summary>
    private static string BuildSummary(string? resultText) {
        var text = resultText ?? string.Empty;
        return text.Length > ToolResultSummaryLimit
            ? string.Concat(text.AsSpan(0, ToolResultSummaryLimit), "...")
            : text;
    }

    /// <summary>
    /// 工具结果原始输出投影（raw_output + hidden_lines）— 多行折叠语义，对齐基准 terminal.ts
    /// renderTruncatedContent：单行结果不投影（summary 已完整表达，旧事件形态零变化）；
    /// 多行超预览上限（3+1 行）折叠，hiddenLines = 存量内容行数 − 预览上限（展开可达行数口径 —
    /// 不再用全文估算，估算值会让展开名不副实）；超长按 64K 字符上限截断 + 尾行截断注记，
    /// 防 64MB 原始输出撑爆内存事件链与渲染管线；折叠外仅多 1 行时全显（基准特例 — 4 行直显比折叠提示省一行）。
    /// 与 engine BridgeEventConsumer.ProjectRawOutput 逐行为镜像（Core 零依赖，双端各自维护）。
    /// </summary>
    private static (string? RawOutput, int HiddenLines) ProjectRawOutput(string? resultText) {
        var text = resultText?.TrimEnd();
        if (string.IsNullOrEmpty(text) || text.AsSpan().IndexOf('\n') < 0) {
            return (null, 0);
        }

        var preTruncated = text.Length > ToolResultRawOutputLimit;
        var content = preTruncated
            ? string.Concat(text.AsSpan(0, ToolResultRawOutputLimit), "\n", ToolResultTruncationNote)
            : text;
        var contentLines = 1 + content.AsSpan().Count('\n');
        var hiddenLines = contentLines - ToolResultPreviewLines;
        return hiddenLines <= 1
            ? (content, 0)
            : (content, hiddenLines);
    }

    /// <summary>引擎 StructuredPatchHunk[] → Core 零依赖 DiffHunk[] 渲染投影（空/ null → null 维持纯文本摘要形态；
    /// TASK066 F1 行号贯通 — PatchLine.OldLineNumber/NewLineNumber 引擎真值直投影，gutter 渲染数据源）。</summary>
    private static DiffHunk[]? ProjectPatch(StructuredPatchHunk[]? patch) =>
        patch is null || patch.Length == 0 ? null
            : patch.Select(static hunk => new DiffHunk {
                Header = hunk.Header,
                Lines = hunk.Lines.Select(static line => new CoreDiffLine {
                    Kind = (DiffLineKind)(byte)line.Type,
                    Content = line.Content,
                    OldLineNumber = line.OldLineNumber,
                    NewLineNumber = line.NewLineNumber,
                }).ToArray(),
            }).ToArray();
}

/// <summary>
/// 会话级消息序号（ADR 0165）— 每条查询各自持有 consumer 后，MessageId 仍需跨查询递增
/// （Ctrl+O 定位 / transcript 对账依赖会话内唯一序号）；由宿主持有一个实例注入各查询 consumer。
/// </summary>
public sealed class MessageIdSequence {
    private int _value;

    /// <summary>取下一个序号（1 起，并发安全）。</summary>
    public int Next() => Interlocked.Increment(ref _value);
}
