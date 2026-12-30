namespace JoinCode.Adapters;

/// <summary>
/// bridge 事件消费器 — IEventConsumer 的 TUI bridge 实现（第三实现：CLI DX/CliEventConsumer、GUI、bridge）：
/// 引擎回调实时映射为 ADR 0141 事件行写 stdout（newline-delimited JSON）。
/// OnText → token_delta + OnDone 时 assistant_message(完整文本) + token_usage(用量汇总)；
/// OnThinking 首次 → thinking_started、进入产出（OnText/OnToolStart）→ thinking_ended(墙钟差)；
/// OnToolStart/OnToolEnd → tool_call/tool_result（结果带原始输出预截断投影）。
/// 回合生命周期事件（turn_started/completed/interrupted）由 BridgeServeLoop 负责，本类只管回合内部事件。
/// </summary>
public sealed class BridgeEventConsumer : IResettableEventConsumer {
    /// <summary>工具结果摘要截断上限（对齐 CliEventConsumer 的 200 字符显示截断）。</summary>
    private static readonly int ToolResultSummaryLimit = FeatureFlagCatalog.GetInt("BridgeEventConsumer.ToolResultSummaryLimit"); // yaml默认 200

    /// <summary>工具结果原始输出预览行数上限（对齐基准 terminal.ts MAX_LINES_TO_SHOW=3 — 超出折叠）。</summary>
    private static readonly int ToolResultPreviewLines = FeatureFlagCatalog.GetInt("BridgeEventConsumer.ToolResultPreviewLines"); // yaml默认 3

    /// <summary>工具结果原始输出存储上限（字符）— 点击原地展开必须能看全常见输出；
    /// 旧值 960（= 基准 renderTruncatedContent 的 3 行渲染前缀预算）把数据本身截掉，
    /// 展开零新增行 = 数据丢失。64K 覆盖常见 read/grep 输出，同时防 64MB dump 撑爆 JSON 事件行。</summary>
    private static readonly int ToolResultRawOutputLimit = FeatureFlagCatalog.GetInt("BridgeEventConsumer.ToolResultRawOutputLimit"); // yaml默认 64 * 1024

    /// <summary>预截断注记 — 追加在截断内容尾部（折叠态只显示前 3 行不可见；展开末行诚实告知缺失）。</summary>
    private const string ToolResultTruncationNote = "… (输出超出 64K 字符上限，已截断)";

    private readonly TextWriter _stdout;
    private readonly Func<long> _wallClock;
    private readonly StringBuilder _fullResponse = new();
    private long? _thinkingStartMs;
    private bool _thinkingSignalled;
    private ulong? _ackSeq;
    private QueryId? _queryId;

    /// <summary>构造函数 — 注入事件输出口与墙钟（测试注入确定性时钟）。</summary>
    public BridgeEventConsumer(TextWriter stdout, Func<long>? wallClock = null) {
        _stdout = stdout;
        _wallClock = wallClock ?? (static () => Environment.TickCount64);
    }

    /// <summary>设置回函确认流水号（ADR 0150）— BridgeServeLoop 在回合开始前调用，回合内事件带此 ack_seq。</summary>
    public void SetAckSeq(ulong? seq) => _ackSeq = seq;

    /// <summary>设置当前查询身份（ADR 0165）— 回合内查询事件带此 queryId；background_task 例外。</summary>
    public void SetQueryId(QueryId? queryId) => _queryId = queryId;

    /// <summary>重置状态（新一轮对话前由 BridgeServeLoop 调用，防跨回合泄漏）。</summary>
    public void Reset() {
        _fullResponse.Clear();
        _thinkingStartMs = null;
        _thinkingSignalled = false;
        _ackSeq = null;
        _queryId = null;
    }

    /// <summary>收到文本内容 → token_delta(length, text)（M8-1 逐字流式 — 携带增量文本，TUI StreamingTextItem 消费）；思考结束时结算 thinking_ended。</summary>
    public void OnText(string content) {
        EndThinkingIfActive();
        if (content.Length == 0)
            return;
        _fullResponse.Append(content);
        WriteEvent(new Cli.Bridge.BridgeEvent.TokenDelta(content.Length, content));
    }

    /// <summary>收到思考内容 — 回合内首个思考发 thinking_started 并记录墙钟（回合内单次信号，Reset 后新回合再发）。</summary>
    public void OnThinking(string thinking) {
        if (thinking.Length == 0 || _thinkingSignalled)
            return;
        _thinkingSignalled = true;
        _thinkingStartMs = _wallClock();
        WriteEvent(new Cli.Bridge.BridgeEvent.ThinkingStarted());
    }

    /// <summary>工具调用开始 → tool_call(name, args)；思考结束时结算 thinking_ended。</summary>
    public void OnToolStart(string toolName, ToolCallId? toolCallId, string? arguments) {
        EndThinkingIfActive();
        WriteEvent(new Cli.Bridge.BridgeEvent.ToolCall(toolName, arguments ?? string.Empty));
    }

    /// <summary>工具调用结束 → tool_result(截断摘要 + 结构化 isError + 结构化补丁投影 + 原始输出预截断投影)。
    /// TASK069-M2/M5 — isError 以结构化字段下发（此前只折进摘要文本前缀，TUI 无法给圆点上色/走错误形态）。</summary>
    public void OnToolEnd(string toolName, string? resultText, ToolCallId? toolCallId, bool isError, StructuredPatchHunk[]? patch, string? errorCode = null) {
        var (rawOutput, hiddenLines) = ProjectRawOutput(resultText);
        WriteEvent(new Cli.Bridge.BridgeEvent.ToolResult(BuildSummary(resultText), ProjectPatch(patch), rawOutput, hiddenLines, isError));
    }

    /// <summary>工具调用进度 → tool_progress（TASK065 P3 — Bash/PowerShell 执行中输出快照流式上屏；
    /// progressType 透传引擎侧既有类型；null message 空串投影 — TUI 侧更新为空尾巴自然收敛）。</summary>
    public void OnToolProgress(string toolName, string progressType, string? progressMessage, long? elapsedTimeMs = null) {
        WriteEvent(new Cli.Bridge.BridgeEvent.ToolProgress(toolName, progressType, progressMessage ?? string.Empty, elapsedTimeMs));
    }

    /// <summary>检测到循环输出 — TUI 不消费，忽略。</summary>
    public void OnLoopDetected(int triggerCount, int loopStartIndex, string? repeatedPattern) {
    }

    /// <summary>计时摘要 — TUI 不消费，忽略。</summary>
    public void OnTimingSummary(string summary) {
    }

    /// <summary>流式响应完成 → 思考结算 + assistant_message(完整文本) + token_usage(用量汇总 — usage null 不发)。</summary>
    public void OnDone(TokenUsage? usage, string? modelId, string? stopReason = null) {
        EndThinkingIfActive();
        if (_fullResponse.Length > 0)
            WriteEvent(new Cli.Bridge.BridgeEvent.AssistantMessage(_fullResponse.ToString()));
        WriteTokenUsageIfAvailable(usage);
    }

    /// <summary>子代理启动 → subagent_started（DSG041 批3 — 显式实现：DIM 默认实现经类类型调用不可见）。</summary>
    public void OnSubagentStarted(AgentCoreIdentity agent, string description) {
        WriteEvent(new Cli.Bridge.BridgeEvent.SubagentStarted(agent.AgentId, agent.DisplayName ?? string.Empty, description));
    }

    /// <summary>子代理工具活动 → subagent_tool_use（原地更新组条目不逐条刷屏）。</summary>
    public void OnSubagentToolUse(AgentId subagentId, string toolName, string summary, int tokenGain) {
        WriteEvent(new Cli.Bridge.BridgeEvent.SubagentToolUse(subagentId, toolName, summary, tokenGain));
    }

    /// <summary>子代理完成 → subagent_finished（条目定格，isError 聚合组头；tokenTotal 完成态权威校正）。</summary>
    public void OnSubagentFinished(AgentId subagentId, bool isError, int tokenTotal, TokenUsage? usage = null) {
        WriteEvent(new Cli.Bridge.BridgeEvent.SubagentFinished(subagentId, isError, tokenTotal));
    }

    /// <summary>上下文余量 → context_usage（M8-7 — 每回合 Done 后 footer 告警；显式实现：DIM 默认实现经类类型调用不可见）。</summary>
    public void OnContextUsage(int promptTokens, int contextWindowTokens, int percentLeft) {
        WriteEvent(new Cli.Bridge.BridgeEvent.ContextUsage(promptTokens, contextWindowTokens, percentLeft));
    }

    /// <summary>后台任务状态更新 → background_task（M8-8 — 事件泵直推；显式实现：DIM 默认实现经类类型调用不可见，
    /// 缺显式实现时泵经 IEventConsumer 调用会静默落入接口空实现 — DSG041 批3 先例）。</summary>
    public void OnBackgroundTask(string kind, TaskId taskId, string description, string state, string? detail = null) {
        WriteEvent(new Cli.Bridge.BridgeEvent.BackgroundTask(kind, taskId, description, state, detail));
    }

    /// <summary>蜂群编队快照 → swarm_updated（按 SwarmId 原地 upsert 到 TUI 蜂群树卡片）。</summary>
    public void OnSwarmUpdated(SwarmId swarmId, string formation, IReadOnlyList<SwarmNodeSummary> nodes, int elapsedMs = 0) =>
        WriteEvent(new Cli.Bridge.BridgeEvent.SwarmUpdated(swarmId.Value, formation, nodes, elapsedMs));

    /// <summary>上下文压缩完成 → compact_completed（TASK070 C6/DSG046 — 手动 /compact 与回合末自动压缩共用出口；
    /// TUI 侧 Reset 用量警告 + 通知上屏。显式实现：DIM 默认实现经类类型调用不可见 — DSG041 批3 先例）。</summary>
    public void OnCompactCompleted(int messagesSummarized, long originalTokens, long compressedTokens, bool isAuto) {
        WriteEvent(new Cli.Bridge.BridgeEvent.CompactCompleted(messagesSummarized, originalTokens, compressedTokens, isAuto));
    }

    /// <summary>引擎阶段状态 → status（"compacting" = 上下文压缩进行中，null = 阶段结束；TUI spinner 行提示；
    /// 显式实现：DIM 默认实现经类类型调用不可见 — DSG041 批3 先例）。</summary>
    public void OnStatus(string? status, string? permissionMode = null) {
        WriteEvent(new Cli.Bridge.BridgeEvent.StatusChanged(status));
    }

    /// <summary>速率限制快照 → rate_limit（IRateLimitTracker 更新 — 三参直投影）。</summary>
    public void OnRateLimit(string status, long? resetsAt, string? rateLimitType) {
        WriteEvent(new Cli.Bridge.BridgeEvent.RateLimit(status, resetsAt, rateLimitType));
    }

    /// <summary>Hook 开始执行 → hook_started（HookStartedEvent — HookId 取 Value 字符串化）。</summary>
    public void OnHookStarted(HookId hookId, string hookName, string hookEvent) {
        WriteEvent(new Cli.Bridge.BridgeEvent.HookStarted(hookId.Value, hookName, hookEvent));
    }

    /// <summary>Hook 执行中输出 → hook_progress（HookProgressEvent stdout/stderr 片段）。</summary>
    public void OnHookProgress(HookId hookId, string hookName, string hookEvent, string? stdout, string? stderr) {
        WriteEvent(new Cli.Bridge.BridgeEvent.HookProgress(hookId.Value, hookName, hookEvent, stdout, stderr));
    }

    /// <summary>Hook 执行结束 → hook_response（HookResponseEvent — output/stdout/stderr/exitCode/outcome 原样透传）。</summary>
    public void OnHookResponse(HookId hookId, string hookName, string hookEvent, string? output, string? stdout, string? stderr, int? exitCode, string outcome) {
        WriteEvent(new Cli.Bridge.BridgeEvent.HookResponse(hookId.Value, hookName, hookEvent, output, stdout, stderr, exitCode, outcome));
    }

    /// <summary>会话累计费用 → session_cost（ICostTracker 权威值 — 每回合记账后上报；TUI 常驻区/statusline {cost} 数据源）。</summary>
    public void OnSessionCost(decimal costUsd) {
        WriteEvent(new Cli.Bridge.BridgeEvent.SessionCost(costUsd));
    }

    /// <summary>自动重试通知 → retry（TASK070 E2/DSG046 — 四参直投影，TUI spinner 行提示；
    /// 显式实现：DIM 默认实现经类类型调用不可见 — DSG041 批3 先例）。</summary>
    public void OnRetry(string reason, int attempt, int maxRetries, int delayMs) {
        WriteEvent(new Cli.Bridge.BridgeEvent.Retry(reason, attempt, maxRetries, delayMs));
    }

    /// <summary>系统旁白 → system_notice（TASK130-A5 — hook systemMessage 上屏；不并入 assistant_message，
    /// 否则会进上下文历史。显式实现：DIM 默认实现经类类型调用不可见 — DSG041 批3 先例）。</summary>
    public void OnSystemNotice(string message) {
        if (!string.IsNullOrEmpty(message)) {
            WriteEvent(new Cli.Bridge.BridgeEvent.SystemNotice(message));
        }
    }

    /// <summary>回合用量汇总 → token_usage 事件（OnDone 收尾发射；usage null 不发 — 无数据不噪音；
    /// context 余量走 context_usage 独立事件（OnContextUsage — 上游 M8-7 权威数据源））。</summary>
    private void WriteTokenUsageIfAvailable(TokenUsage? usage) {
        if (usage is null) {
            return;
        }

        WriteEvent(new Cli.Bridge.BridgeEvent.TokenUsage(usage.PromptTokens, usage.CompletionTokens));
    }

    /// <summary>思考结束结算（进入产出或回合结束时调用，幂等）。</summary>
    private void EndThinkingIfActive() {
        if (_thinkingStartMs is not long start)
            return;
        _thinkingStartMs = null;
        WriteEvent(new Cli.Bridge.BridgeEvent.ThinkingEnded(Math.Max(0, _wallClock() - start)));
    }

    /// <summary>工具结果摘要：纯内容截断（TASK069-M5 — 错误标记不再拼进摘要文本，改由
    /// `isError` 结构化字段承载，渲染侧归一为基准 `Error: ` 前缀 + error 色块）。</summary>
    private static string BuildSummary(string? resultText) {
        var text = resultText ?? string.Empty;
        return text.Length > ToolResultSummaryLimit
            ? string.Concat(text.AsSpan(0, ToolResultSummaryLimit), "...")
            : text;
    }

    /// <summary>
    /// 工具结果原始输出投影（raw_output + hidden_lines）— 多行折叠语义，对齐基准 terminal.ts
    /// renderTruncatedContent：单行结果不投影（summary 已完整表达，旧 JSON golden 零破坏）；
    /// 多行超预览上限（3+1 行）折叠，hiddenLines = 存量内容行数 − 预览上限（展开可达行数口径 —
    /// 不再用全文估算，估算值会让展开名不副实）；超长按 64K 字符上限截断 + 尾行截断注记，
    /// 防 64MB 原始输出撑爆 JSON 事件行；折叠外仅多 1 行时全显（基准特例 — 4 行直显比折叠提示省一行）。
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

    /// <summary>引擎 StructuredPatchHunk[] → BridgeDiffHunk[] 协议投影（渲染子集 header+lines[kind,content,lineNumber]；
    /// TASK066 F1 行号贯通 — PatchLine.OldLineNumber/NewLineNumber 引擎真值直投影（gutter 渲染数据源）；
    /// 空/null → null，WhenWritingNull 不输出字段 — 与 native_tui InProcessEventConsumer.ProjectPatch 语义一致）。</summary>
    private static Cli.Bridge.BridgeEvent.BridgeDiffHunk[]? ProjectPatch(StructuredPatchHunk[]? patch) =>
        patch is null || patch.Length == 0 ? null
            : patch.Select(static hunk => new Cli.Bridge.BridgeEvent.BridgeDiffHunk {
                Header = hunk.Header,
                Lines = hunk.Lines.Select(static line => new Cli.Bridge.BridgeEvent.BridgeDiffLine {
                    Kind = (Cli.Bridge.BridgeEvent.BridgeDiffLineKind)(byte)line.Type,
                    Content = line.Content,
                    OldLineNumber = line.OldLineNumber,
                    NewLineNumber = line.NewLineNumber,
                }).ToArray(),
            }).ToArray();

    /// <summary>写一条事件行（单次 Write 保证行原子性 + LF + Flush，协议统一 \n；外层配 TextWriter.Synchronized；
    /// ADR 0150 — 回合内事件带 _ackSeq 关联触发的请求 seq）。</summary>
    private void WriteEvent(Cli.Bridge.BridgeEvent bridgeEvent) {
        if (_ackSeq is { } seq && bridgeEvent.AckSeq is null)
            bridgeEvent = bridgeEvent with { AckSeq = seq };
        // background_task 自带 TaskId，属会话级 upsert，不打查询 queryId（ADR 0165）
        if (_queryId is { IsEmpty: false } queryId
            && bridgeEvent.QueryId is null
            && bridgeEvent is not Cli.Bridge.BridgeEvent.BackgroundTask)
            bridgeEvent = bridgeEvent with { QueryId = queryId };
        _stdout.Write(Cli.Bridge.BridgeProtocol.SerializeEvent(bridgeEvent) + "\n");
        _stdout.Flush();
    }
}
